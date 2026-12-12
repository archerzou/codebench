using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;

namespace Web.Api.Features.Submissions;

/// <summary>
/// <c>GET /submissions/{id}</c> — status, verdict and per-test results; the editor polls it after a Run or Submit.
/// An owned submission is visible only to its owner holding <c>submissions:read-own</c>; anyone else gets 404 (EP-07).
/// An anonymous Run has no owner and is read back by its id alone (a random v7 id, never listed anywhere).
/// Hidden tests expose name, pass/fail and timings, plus a fixed message when they fail — never the worker's message or
/// details, which may quote inputs or expected values (QY-04). That redaction happens in the SQL projection.
/// </summary>
public static class GetSubmission
{
    /// <summary>The only text a failed hidden test ever shows.</summary>
    public const string HiddenTestFailedMessage = "Hidden test failed.";

    public sealed record Query(Guid SubmissionId) : IQuery<Response>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required Guid ProblemId { get; init; }

        public required int ProblemVersion { get; init; }

        public required SubmissionKind Kind { get; init; }

        public required SubmissionStatus Status { get; init; }

        public Verdict? Verdict { get; init; }

        public string? CompilerOutput { get; init; }

        public required DateTime CreatedAt { get; init; }

        public DateTime? GradedAt { get; init; }

        public required IReadOnlyList<TestResult> Tests { get; init; }

        public sealed record TestResult
        {
            public required string Name { get; init; }

            public required bool Hidden { get; init; }

            public required bool Passed { get; init; }

            public required long ElapsedMicros { get; init; }

            public required long AllocatedBytes { get; init; }

            public string? Message { get; init; }

            /// <summary>Grader-specific detail (e.g. budgets, plan output); always null for hidden tests.</summary>
            public JsonElement? Details { get; init; }
        }
    }

    internal sealed class Handler(
        ApplicationDbContext db,
        IUserContext userContext,
        PermissionProvider permissionProvider)
        : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            var submission = await db.Submissions.AsNoTracking()
                .Where(s => s.Id == query.SubmissionId)
                .Select(s => new
                {
                    s.Id,
                    s.UserId,
                    s.ProblemId,
                    s.ProblemVersion,
                    s.Kind,
                    s.Status,
                    s.Verdict,
                    s.CompilerOutput,
                    s.CreatedAt,
                    s.GradedAt
                })
                .SingleOrDefaultAsync(cancellationToken);

            if (submission is null)
            {
                return Result.Failure<Response>(SubmissionErrors.NotFound(query.SubmissionId));
            }

            // Owned: the owner only, and a foreign id is 404, not 403 (EP-07). Unowned (anonymous Run): the id is enough.
            if (submission.UserId is { } ownerId && !await IsReadableOwnerAsync(ownerId, cancellationToken))
            {
                return Result.Failure<Response>(SubmissionErrors.NotFound(query.SubmissionId));
            }

            // Ordered as on the problem page (TestCase.Order), then by name for tests the current version no longer has.
            var tests = await db.SubmissionTestResults.AsNoTracking()
                .Where(r => r.SubmissionId == submission.Id)
                .OrderBy(r => db.TestCases
                    .Where(t => t.ProblemId == submission.ProblemId && t.Name == r.TestName)
                    .Select(t => (int?)t.Order)
                    .FirstOrDefault() ?? int.MaxValue)
                .ThenBy(r => r.TestName)
                .Select(r => new
                {
                    r.TestName,
                    r.IsHidden,
                    r.Passed,
                    r.ElapsedMicros,
                    r.AllocatedBytes,
                    // The worker's text for a hidden test is never even selected.
                    Message = r.IsHidden ? null : r.Message,
                    DetailsJson = r.IsHidden ? null : r.DetailsJson
                })
                .ToListAsync(cancellationToken);

            return new Response
            {
                Id = submission.Id,
                ProblemId = submission.ProblemId,
                ProblemVersion = submission.ProblemVersion,
                Kind = submission.Kind,
                Status = submission.Status,
                Verdict = submission.Verdict,
                CompilerOutput = submission.CompilerOutput,
                CreatedAt = submission.CreatedAt,
                GradedAt = submission.GradedAt,
                Tests = [.. tests.Select(t => new Response.TestResult
                {
                    Name = t.TestName,
                    Hidden = t.IsHidden,
                    Passed = t.Passed,
                    ElapsedMicros = t.ElapsedMicros,
                    AllocatedBytes = t.AllocatedBytes,
                    Message = t.IsHidden && !t.Passed ? HiddenTestFailedMessage : t.Message,
                    Details = JsonText.ParseOrNull(t.DetailsJson)
                })]
            };
        }

        /// <summary>The caller is the owner and may read their own submissions (a disabled account holds no permissions).</summary>
        private async Task<bool> IsReadableOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
        {
            if (!userContext.IsAuthenticated || !userContext.TryGetUserId(out Guid userId) || userId != ownerId)
            {
                return false;
            }

            IReadOnlySet<string> permissions = await permissionProvider.GetForExternalIdAsync(userContext.ExternalId, cancellationToken);
            return permissions.Contains(Permissions.SubmissionsReadOwn);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            // Anonymous on purpose (EP-04): anonymous Runs are read back by id; ownership of every other submission is
            // enforced in the handler (EP-07).
            app.MapGet("submissions/{id:guid}", async (Guid id, IQueryHandler<Query, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(id), cancellationToken)).Match(Results.Ok, CustomResults.Problem))
            .AllowAnonymous()
            .WithName(nameof(GetSubmission))
            .Produces<Response>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithTags(Tags.Submissions);
        }
    }
}
