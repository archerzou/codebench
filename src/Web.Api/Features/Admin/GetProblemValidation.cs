using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/problems/{id}/validation</c> — the latest validation run of a problem (3A.4), polled after
/// <c>ValidateProblem</c>: status, verdict, compiler output and per-test time / allocations next to each test's current
/// budgets. <c>isCurrent</c> says whether it still describes the draft as it is now (content, tests, reference); only a
/// current, passed validation lets <c>PublishProblem</c> through. Hidden test names and timings are admin-only data.
/// </summary>
public static class GetProblemValidation
{
    private static readonly JsonSerializerOptions ResultsJson = new(JsonSerializerDefaults.Web);

    public sealed record Query(Guid ProblemId) : IQuery<Response>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required ProblemValidationStatus Status { get; init; }

        public required Verdict? Verdict { get; init; }

        public required string? CompilerOutput { get; init; }

        public required DateTime CreatedAt { get; init; }

        public required DateTime? CompletedAt { get; init; }

        /// <summary>True when the draft hasn't changed since this run (same fingerprint).</summary>
        public required bool IsCurrent { get; init; }

        public required IReadOnlyList<TestResult> Tests { get; init; }
    }

    public sealed record TestResult
    {
        public required string Name { get; init; }

        public required bool Hidden { get; init; }

        public required bool Passed { get; init; }

        public required long ElapsedMicros { get; init; }

        public required long AllocatedBytes { get; init; }

        public string? Message { get; init; }

        /// <summary>The test's current budgets (null when the test was renamed or removed since the run).</summary>
        public int? TimeBudgetMs { get; init; }

        public long? AllocBudgetBytes { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            Problem? problem = await db.Problems.AsNoTracking().SingleOrDefaultAsync(p => p.Id == query.ProblemId, cancellationToken);
            if (problem is null)
            {
                return Result.Failure<Response>(ProblemErrors.NotFoundById(query.ProblemId));
            }

            var run = await db.ProblemValidations.AsNoTracking()
                .Where(v => v.ProblemId == query.ProblemId)
                .OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id)
                .Select(v => new { v.Id, v.Fingerprint, v.Status, v.Verdict, v.CompilerOutput, v.ResultsJson, v.CreatedAt, v.CompletedAt })
                .FirstOrDefaultAsync(cancellationToken);
            if (run is null)
            {
                return Result.Failure<Response>(ProblemErrors.NoValidation(query.ProblemId));
            }

            List<TestCase> tests = await db.TestCases.AsNoTracking()
                .Where(t => t.ProblemId == query.ProblemId)
                .OrderBy(t => t.Order)
                .ToListAsync(cancellationToken);
            Dictionary<string, TestCase> byName = tests.ToDictionary(t => t.Name, StringComparer.Ordinal);

            List<TestResult> results = run.ResultsJson is null
                ? []
                : JsonSerializer.Deserialize<List<TestResult>>(run.ResultsJson, ResultsJson) ?? [];

            return new Response
            {
                Id = run.Id,
                Status = run.Status,
                Verdict = run.Verdict,
                CompilerOutput = run.CompilerOutput,
                CreatedAt = run.CreatedAt,
                CompletedAt = run.CompletedAt,
                IsCurrent = problem.Status == ProblemStatus.Draft && ProblemFingerprint.Of(problem, tests).Fingerprint == run.Fingerprint,
                Tests = [.. results.Select(r => byName.TryGetValue(r.Name, out TestCase? test)
                    ? r with { TimeBudgetMs = test.TimeBudgetMs, AllocBudgetBytes = test.AllocBudgetBytes }
                    : r)]
            };
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("problems/{id:guid}/validation", async (Guid id, IQueryHandler<Query, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(id), cancellationToken)).Match(Results.Ok, CustomResults.Problem))
            .WithName(nameof(GetProblemValidation))
            .Produces<Response>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        }
    }
}
