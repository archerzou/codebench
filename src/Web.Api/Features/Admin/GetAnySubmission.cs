using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Submissions;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/submissions/{id}</c> — any submission with its <b>code</b> and every test result, hidden ones included with
/// their message and details (3A.6, <c>submissions:read-all</c>; admin routes are QY-04's only exception). The learner's own
/// view (<c>GetSubmission</c>) keeps redacting hidden results.
/// </summary>
public static class GetAnySubmission
{
    public sealed record Query(Guid SubmissionId) : IQuery<Response>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required Guid? UserId { get; init; }

        public required string? UserEmail { get; init; }

        public required Guid ProblemId { get; init; }

        public required string ProblemSlug { get; init; }

        public required int ProblemVersion { get; init; }

        public required SubmissionKind Kind { get; init; }

        public required SubmissionStatus Status { get; init; }

        public required Verdict? Verdict { get; init; }

        public required string Code { get; init; }

        public required string? CompilerOutput { get; init; }

        public required DateTime CreatedAt { get; init; }

        public required DateTime? GradedAt { get; init; }

        public required IReadOnlyList<TestResult> Tests { get; init; }
    }

    public sealed record TestResult
    {
        public required string Name { get; init; }

        public required bool Hidden { get; init; }

        public required bool Passed { get; init; }

        public required long ElapsedMicros { get; init; }

        public required long AllocatedBytes { get; init; }

        public required string? Message { get; init; }

        public required JsonElement? Details { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            // One snapshot (PR #63 review): the recorder commits the verdict and the results together; separate reads could
            // pair "Pending" with results recorded in between. Read-only: disposed, never committed.
            await using IDbContextTransaction? snapshot = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                : null;

            Response? submission = await db.Submissions.AsNoTracking()
                .Where(s => s.Id == query.SubmissionId)
                .Select(s => new Response
                {
                    Id = s.Id,
                    UserId = s.UserId,
                    UserEmail = db.Users.Where(u => u.Id == s.UserId).Select(u => u.Email).FirstOrDefault(),
                    ProblemId = s.ProblemId,
                    ProblemSlug = db.Problems.Where(p => p.Id == s.ProblemId).Select(p => p.Slug).First(),
                    ProblemVersion = s.ProblemVersion,
                    Kind = s.Kind,
                    Status = s.Status,
                    Verdict = s.Verdict,
                    Code = s.Code,
                    CompilerOutput = s.CompilerOutput,
                    CreatedAt = s.CreatedAt,
                    GradedAt = s.GradedAt,
                    Tests = Array.Empty<TestResult>()
                })
                .SingleOrDefaultAsync(cancellationToken);

            if (submission is null)
            {
                return Result.Failure<Response>(SubmissionErrors.NotFound(query.SubmissionId));
            }

            var results = await db.SubmissionTestResults.AsNoTracking()
                .Where(r => r.SubmissionId == query.SubmissionId)
                .Select(r => new { r.TestName, r.IsHidden, r.Passed, r.ElapsedMicros, r.AllocatedBytes, r.Message, r.DetailsJson })
                .ToListAsync(cancellationToken);

            // Problem order where the test still exists (a later version may have renamed it), then by name.
            Dictionary<string, int> order = await db.TestCases.AsNoTracking()
                .Where(t => t.ProblemId == submission.ProblemId)
                .ToDictionaryAsync(t => t.Name, t => t.Order, StringComparer.Ordinal, cancellationToken);

            return submission with
            {
                Tests = [.. results
                    .OrderBy(r => order.GetValueOrDefault(r.TestName, int.MaxValue)).ThenBy(r => r.TestName, StringComparer.Ordinal)
                    .Select(r => new TestResult
                    {
                        Name = r.TestName,
                        Hidden = r.IsHidden,
                        Passed = r.Passed,
                        ElapsedMicros = r.ElapsedMicros,
                        AllocatedBytes = r.AllocatedBytes,
                        Message = r.Message,
                        Details = JsonText.ParseOrNull(r.DetailsJson)
                    })]
            };
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("submissions/{id:guid}", async (Guid id, IQueryHandler<Query, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(id), cancellationToken)).Match(Results.Ok, CustomResults.Problem))
            .HasPermission(Permissions.SubmissionsReadAll)
            .WithName(nameof(GetAnySubmission))
            .Produces<Response>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        }
    }
}
