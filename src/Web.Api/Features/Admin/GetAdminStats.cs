using System.Text.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using NATS.Client.Core;
using NATS.Client.JetStream;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/stats?days=14</c> — the admin dashboard (3A.6, guide 09 "GetAdminStats response", <c>stats:read</c>): users,
/// problems by status, submissions per day and by verdict, grading latency p50 / p95, the hardest problems, and the number
/// of grading jobs waiting. Computed with SQL and cached 60 s under <c>admin:stats:{days}</c> (QY-05, expiry only).
/// <c>queue.pendingJobs</c> comes from the JetStream consumer <c>graders</c> (null when NATS or the consumer isn't there —
/// e.g. no worker has started yet). Live system metrics stay in Grafana; this is about content and learners.
/// </summary>
public static class GetAdminStats
{
    public const int DefaultDays = 14;
    public const int MaxDays = 90;

    /// <summary>A problem needs this many graded Submits in the window to be ranked as "hardest".</summary>
    public const int MinSubmitsForRanking = 5;

    private static readonly JsonSerializerOptions LatencyJson = new(JsonSerializerDefaults.Web);

    public sealed record Query(int Days = DefaultDays) : IQuery<Response>;

    public sealed record Response(
        UserStats Users,
        ProblemStats Problems,
        SubmissionStats Submissions,
        IReadOnlyList<HardProblem> HardestProblems,
        QueueStats Queue);

    public sealed record UserStats(int Total, int NewLast7Days);

    public sealed record ProblemStats(int Published, int Draft, int Archived);

    public sealed record SubmissionStats(
        int Last24h, IReadOnlyList<DayCount> PerDay, IReadOnlyDictionary<string, int> Verdicts, Latency GradingLatencyMs);

    public sealed record DayCount(DateOnly Date, int Count);

    public sealed record Latency(double? P50, double? P95);

    public sealed record HardProblem(string Slug, double AcceptanceRate, int Submits);

    public sealed record QueueStats(long? PendingJobs);

    internal sealed class Handler(
        ApplicationDbContext db,
        HybridCache cache,
        INatsJSContext jetStream,
        IDateTimeProvider clock,
        ILogger<GetAdminStats.Handler> logger)
        : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            int days = Math.Clamp(query.Days, 1, MaxDays);
            return await cache.GetOrCreateAsync(
                AdminCacheKeys.Stats(days),
                (Handler: this, Days: days),
                static async (state, ct) => await state.Handler.ComputeAsync(state.Days, ct),
                AdminCacheKeys.StatsEntryOptions,
                cancellationToken: cancellationToken);
        }

        private async Task<Response> ComputeAsync(int days, CancellationToken cancellationToken)
        {
            DateTime now = clock.UtcNow;
            DateTime since = now.Date.AddDays(-(days - 1));   // midnight UTC of the first day in the window

            var users = new UserStats(
                await db.Users.CountAsync(u => u.DeletedAt == null, cancellationToken),
                await db.Users.CountAsync(u => u.DeletedAt == null && u.CreatedAt >= now.AddDays(-7), cancellationToken));

            Dictionary<ProblemStatus, int> byStatus = await db.Problems
                .Where(p => p.DraftOfProblemId == null)   // a draft copy is an edit, not another problem
                .GroupBy(p => p.Status)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
            var problems = new ProblemStats(
                byStatus.GetValueOrDefault(ProblemStatus.Published),
                byStatus.GetValueOrDefault(ProblemStatus.Draft),
                byStatus.GetValueOrDefault(ProblemStatus.Archived));

            IQueryable<Submission> window = db.Submissions.Where(s => s.CreatedAt >= since);
            Dictionary<DateTime, int> perDay = await window
                .GroupBy(s => s.CreatedAt.Date)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
            var verdicts = (await window
                    .Where(s => s.Verdict != null)
                    .GroupBy(s => s.Verdict)
                    .Select(g => new { g.Key, Count = g.Count() })
                    .ToListAsync(cancellationToken))
                .ToDictionary(g => g.Key!.Value.ToString(), g => g.Count, StringComparer.Ordinal);

            var submissions = new SubmissionStats(
                await db.Submissions.CountAsync(s => s.CreatedAt >= now.AddHours(-24), cancellationToken),
                [.. Enumerable.Range(0, days).Select(i => since.AddDays(i))
                    .Select(day => new DayCount(DateOnly.FromDateTime(day), perDay.GetValueOrDefault(day)))],
                verdicts,
                await LatencyAsync(since, cancellationToken));

            return new Response(users, problems, submissions, await HardestAsync(since, cancellationToken), new QueueStats(await PendingJobsAsync(cancellationToken)));
        }

        /// <summary>
        /// Created → graded, in milliseconds, over the window's graded submissions: p50 and p95 from <b>one</b> statement, so
        /// both describe the same rows (PR #63 review); both null when there are none. JSON text is the one scalar that
        /// carries the pair through <c>SqlQuery</c>.
        /// </summary>
        private async Task<Latency> LatencyAsync(DateTime since, CancellationToken cancellationToken)
        {
            string json = await db.Database.SqlQuery<string>($"""
                SELECT json_build_object(
                    'p50', percentile_cont(0.5) WITHIN GROUP (ORDER BY ms),
                    'p95', percentile_cont(0.95) WITHIN GROUP (ORDER BY ms))::text AS "Value"
                FROM (SELECT extract(epoch FROM graded_at - created_at) * 1000 AS ms
                      FROM submissions
                      WHERE status = 'Graded' AND graded_at IS NOT NULL AND created_at >= {since}) AS graded
                """).SingleAsync(cancellationToken);

            return JsonSerializer.Deserialize<Latency>(json, LatencyJson) ?? new Latency(null, null);
        }

        /// <summary>The five lowest acceptance rates among problems with enough graded Submits in the window.</summary>
        private async Task<List<HardProblem>> HardestAsync(DateTime since, CancellationToken cancellationToken)
        {
            var ranked = await db.Submissions
                // InternalError is the platform's failure, not the learner's attempt (as in UserProblemProgress): not counted.
                .Where(s => s.Kind == SubmissionKind.Submit && s.Status == SubmissionStatus.Graded && s.CreatedAt >= since
                            && s.Verdict != Verdict.InternalError)
                .GroupBy(s => s.ProblemId)
                .Select(g => new { ProblemId = g.Key, Total = g.Count(), Accepted = g.Count(s => s.Verdict == Verdict.Accepted) })
                .Where(g => g.Total >= MinSubmitsForRanking)
                .OrderBy(g => (double)g.Accepted / g.Total).ThenByDescending(g => g.Total)
                .Take(5)
                .ToListAsync(cancellationToken);

            List<Guid> ids = [.. ranked.Select(r => r.ProblemId)];
            Dictionary<Guid, string> slugs = await db.Problems
                .Where(p => ids.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Slug, cancellationToken);

            return [.. ranked.Select(r => new HardProblem(slugs.GetValueOrDefault(r.ProblemId, "?"), Math.Round((double)r.Accepted / r.Total, 3), r.Total))];
        }

        /// <summary>Jobs not yet delivered to a worker plus those being graded (JetStream consumer <c>graders</c>).</summary>
        private async Task<long?> PendingJobsAsync(CancellationToken cancellationToken)
        {
            try
            {
                INatsJSConsumer consumer = await jetStream.GetConsumerAsync(Streams.Jobs, Consumers.Graders, cancellationToken);
                return Convert.ToInt64(consumer.Info.NumPending) + Convert.ToInt64(consumer.Info.NumAckPending);
            }
            catch (NatsException exception)
            {
                logger.LogInformation(exception, "Grading queue depth unavailable (consumer {Consumer} on {Stream})", Consumers.Graders, Streams.Jobs);
                return null;
            }
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("stats", async (int? days, IQueryHandler<Query, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(days ?? DefaultDays), cancellationToken)).Match(Results.Ok, CustomResults.Problem))
            .HasPermission(Permissions.StatsRead)
            .WithName(nameof(GetAdminStats))
            .Produces<Response>();
        }
    }
}
