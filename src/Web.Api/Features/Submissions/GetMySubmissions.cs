using Microsoft.EntityFrameworkCore;
using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Users;

namespace Web.Api.Features.Submissions;

/// <summary>
/// <c>GET /me/submissions?problemId=&amp;page=&amp;pageSize=</c> — the caller's Runs and Submits, newest first, optionally
/// for one problem. Always filtered by the caller's id (EP-07); paged with the size clamped to 1–100 (QY-03); served by
/// the <c>(user_id, created_at DESC)</c> index. Summaries only — per-test results come from <c>GetSubmission</c>.
/// </summary>
public static class GetMySubmissions
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public sealed record Query(Guid? ProblemId, int Page = 1, int PageSize = DefaultPageSize) : IQuery<PagedList<Response>>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required Guid ProblemId { get; init; }

        public required string ProblemSlug { get; init; }

        public required string ProblemTitle { get; init; }

        public required int ProblemVersion { get; init; }

        public required SubmissionKind Kind { get; init; }

        public required SubmissionStatus Status { get; init; }

        public Verdict? Verdict { get; init; }

        public required DateTime CreatedAt { get; init; }

        public DateTime? GradedAt { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db, IUserContext userContext) : IQueryHandler<Query, PagedList<Response>>
    {
        public async Task<Result<PagedList<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            if (!userContext.TryGetUserId(out Guid userId))
            {
                return Result.Failure<PagedList<Response>>(UserErrors.NotProvisioned);
            }

            IQueryable<Submission> submissions = db.Submissions.AsNoTracking().Where(s => s.UserId == userId);
            if (query.ProblemId is { } problemId)
            {
                submissions = submissions.Where(s => s.ProblemId == problemId);
            }

            IQueryable<Response> responses = submissions
                .OrderByDescending(s => s.CreatedAt)
                .ThenByDescending(s => s.Id)
                .Join(db.Problems, s => s.ProblemId, p => p.Id, (s, p) => new Response
                {
                    Id = s.Id,
                    ProblemId = s.ProblemId,
                    ProblemSlug = p.Slug,
                    ProblemTitle = p.Title,
                    ProblemVersion = s.ProblemVersion,
                    Kind = s.Kind,
                    Status = s.Status,
                    Verdict = s.Verdict,
                    CreatedAt = s.CreatedAt,
                    GradedAt = s.GradedAt
                });

            return await PagedList<Response>.CreateAsync(
                responses,
                Math.Max(query.Page, 1),
                Math.Clamp(query.PageSize, 1, MaxPageSize),
                cancellationToken);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("me/submissions", async (
                Guid? problemId,
                int? page,
                int? pageSize,
                IQueryHandler<Query, PagedList<Response>> handler,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(problemId, page ?? 1, pageSize ?? DefaultPageSize), cancellationToken))
                    .Match(Results.Ok, CustomResults.Problem))
            .HasPermission(Permissions.SubmissionsReadOwn)
            .WithName(nameof(GetMySubmissions))
            .Produces<PagedList<Response>>()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithTags(Tags.Submissions);
        }
    }
}
