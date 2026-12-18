using Microsoft.EntityFrameworkCore;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Submissions;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/submissions?userId=&amp;problemId=&amp;verdict=&amp;kind=&amp;from=&amp;to=&amp;page=&amp;pageSize=</c> — every learner's
/// Runs and Submits, newest first (3A.6, <c>submissions:read-all</c>). Rows carry the user's email and the problem's slug so
/// the table needs no second call; the code and per-test results are in <c>GetAnySubmission</c>.
/// </summary>
public static class ListAllSubmissions
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public sealed record Query(
        Guid? UserId = null,
        Guid? ProblemId = null,
        Verdict? Verdict = null,
        SubmissionKind? Kind = null,
        DateTime? From = null,
        DateTime? To = null,
        int Page = 1,
        int PageSize = DefaultPageSize) : IQuery<PagedList<Response>>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required Guid? UserId { get; init; }

        /// <summary>Null for an anonymous Run.</summary>
        public required string? UserEmail { get; init; }

        public required Guid ProblemId { get; init; }

        public required string ProblemSlug { get; init; }

        public required int ProblemVersion { get; init; }

        public required SubmissionKind Kind { get; init; }

        public required SubmissionStatus Status { get; init; }

        public required Verdict? Verdict { get; init; }

        public required DateTime CreatedAt { get; init; }

        public required DateTime? GradedAt { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, PagedList<Response>>
    {
        public async Task<Result<PagedList<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            IQueryable<Submission> submissions = db.Submissions.AsNoTracking();

            if (query.UserId is { } userId)
            {
                submissions = submissions.Where(s => s.UserId == userId);
            }

            if (query.ProblemId is { } problemId)
            {
                submissions = submissions.Where(s => s.ProblemId == problemId);
            }

            if (query.Verdict is { } verdict)
            {
                submissions = submissions.Where(s => s.Verdict == verdict);
            }

            if (query.Kind is { } kind)
            {
                submissions = submissions.Where(s => s.Kind == kind);
            }

            if (query.From is { } from)
            {
                submissions = submissions.Where(s => s.CreatedAt >= from);
            }

            if (query.To is { } to)
            {
                submissions = submissions.Where(s => s.CreatedAt < to);
            }

            IQueryable<Response> rows = submissions
                .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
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
                    CreatedAt = s.CreatedAt,
                    GradedAt = s.GradedAt
                });

            return await PagedList<Response>.CreateAsync(
                rows, Math.Max(1, query.Page), Math.Clamp(query.PageSize, 1, MaxPageSize), cancellationToken);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("submissions", async (
                Guid? userId,
                Guid? problemId,
                string? verdict,
                string? kind,
                DateTime? from,
                DateTime? to,
                int? page,
                int? pageSize,
                IQueryHandler<Query, PagedList<Response>> handler,
                CancellationToken cancellationToken) =>
            {
                if (!EnumQuery.TryParse(verdict, out Verdict? verdictFilter) || !EnumQuery.TryParse(kind, out SubmissionKind? kindFilter))
                {
                    return CustomResults.Problem(SubmissionErrors.InvalidFilter);
                }

                var query = new Query(userId, problemId, verdictFilter, kindFilter, ToUtc(from), ToUtc(to), page ?? 1, pageSize ?? DefaultPageSize);
                return (await handler.Handle(query, cancellationToken)).Match(Results.Ok, CustomResults.Problem);
            })
            .HasPermission(Permissions.SubmissionsReadAll)
            .WithName(nameof(ListAllSubmissions))
            .Produces<PagedList<Response>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        }

        /// <summary>Timestamps are stored as UTC; a date without a zone is taken as UTC.</summary>
        private static DateTime? ToUtc(DateTime? value) => value switch
        {
            null => null,
            { Kind: DateTimeKind.Utc } utc => utc,
            { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
            { } unspecified => DateTime.SpecifyKind(unspecified, DateTimeKind.Utc)
        };
    }
}
