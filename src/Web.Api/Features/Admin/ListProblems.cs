using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/problems?status=&amp;track=&amp;q=&amp;page=&amp;pageSize=</c> — every problem in any status for the admin
/// table (3A.2). Draft copies (DM-08) aren't rows of their own: their original shows <c>draftId</c> ("unpublished
/// edits"). Not cached: authors expect to see their own change at once.
/// </summary>
public static class ListProblems
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    private const int MaxSearchLength = 100;

    public sealed record Query(
        ProblemStatus? Status = null,
        Track? Track = null,
        string? Q = null,
        int Page = 1,
        int PageSize = DefaultPageSize) : IQuery<PagedList<Response>>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required string Slug { get; init; }

        public required string Title { get; init; }

        public required Track Track { get; init; }

        public required Difficulty Difficulty { get; init; }

        public required ProblemStatus Status { get; init; }

        /// <summary>Publishes so far (0 = never published).</summary>
        public required int Version { get; init; }

        public required bool IsFree { get; init; }

        public required int TestCount { get; init; }

        public required int HiddenTestCount { get; init; }

        /// <summary>The draft copy holding unpublished edits of this Published problem, if any.</summary>
        public required Guid? DraftId { get; init; }

        public required DateTime CreatedAt { get; init; }

        public required DateTime? PublishedAt { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, PagedList<Response>>
    {
        public async Task<Result<PagedList<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            IQueryable<Problem> problems = db.Problems.AsNoTracking().Where(p => p.DraftOfProblemId == null);

            if (query.Status is { } status)
            {
                problems = problems.Where(p => p.Status == status);
            }

            if (query.Track is { } track)
            {
                problems = problems.Where(p => p.Track == track);
            }

            // Slugs and tags are lowercase-canonical (NM-09), so lowercase is the right normal form here.
#pragma warning disable CA1308
            string? search = query.Q?.Trim().ToLowerInvariant().Truncate(MaxSearchLength);
#pragma warning restore CA1308
            if (!string.IsNullOrEmpty(search))
            {
                // Translated to SQL (lower(title), strpos): parameterised, no LIKE wildcards (as GetProblems).
#pragma warning disable CA1304, CA1311, CA1862
                problems = problems.Where(p =>
                    p.Title.ToLower().Contains(search) || p.Slug.Contains(search) || p.Tags.Contains(search));
#pragma warning restore CA1304, CA1311, CA1862
            }

            IQueryable<Response> responses = problems
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Title).ThenBy(p => p.Slug)
                .Select(p => new Response
                {
                    Id = p.Id,
                    Slug = p.Slug,
                    Title = p.Title,
                    Track = p.Track,
                    Difficulty = p.Difficulty,
                    Status = p.Status,
                    Version = p.Version,
                    IsFree = p.IsFree,
                    TestCount = db.TestCases.Count(t => t.ProblemId == p.Id),
                    HiddenTestCount = db.TestCases.Count(t => t.ProblemId == p.Id && t.IsHidden),
                    DraftId = db.Problems.Where(c => c.DraftOfProblemId == p.Id).Select(c => (Guid?)c.Id).FirstOrDefault(),
                    CreatedAt = p.CreatedAt,
                    PublishedAt = p.PublishedAt
                });

            return await PagedList<Response>.CreateAsync(
                responses, Math.Max(1, query.Page), Math.Clamp(query.PageSize, 1, MaxPageSize), cancellationToken);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("problems", async (
                string? status,
                string? track,
                string? q,
                int? page,
                int? pageSize,
                IQueryHandler<Query, PagedList<Response>> handler,
                CancellationToken cancellationToken) =>
            {
                if (!EnumQuery.TryParse(status, out ProblemStatus? statusFilter) || !EnumQuery.TryParse(track, out Track? trackFilter))
                {
                    return CustomResults.Problem(ProblemErrors.InvalidAdminFilter);
                }

                var query = new Query(statusFilter, trackFilter, q, page ?? 1, pageSize ?? DefaultPageSize);

                return (await handler.Handle(query, cancellationToken)).Match(Results.Ok, CustomResults.Problem);
            })
            .WithName(nameof(ListProblems))
            .Produces<PagedList<Response>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        }
    }
}
