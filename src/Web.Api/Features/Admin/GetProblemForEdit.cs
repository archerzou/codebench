using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Database.Configurations;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/problems/{id}</c> — everything the editor needs, <b>including hidden tests and the reference solution</b>
/// (admin routes are QY-04's only exception). Returns the <c>ETag</c> (header + body) that <c>UpdateProblem</c> requires
/// as <c>If-Match</c> (DM-07). For a Published problem, <c>draftId</c> points at its draft copy if one exists (DM-08).
/// </summary>
public static class GetProblemForEdit
{
    public sealed record Query(Guid Id) : IQuery<Response>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required string Slug { get; init; }

        public required string Title { get; init; }

        public required Track Track { get; init; }

        public required Difficulty Difficulty { get; init; }

        public required GraderKind GraderKind { get; init; }

        public required bool IsFree { get; init; }

        public required ProblemStatus Status { get; init; }

        public required int Version { get; init; }

        public required string Signature { get; init; }

        public required string StatementMarkdown { get; init; }

        public required string StarterCode { get; init; }

        public required string ReferenceSolution { get; init; }

        public required ProblemLimits Limits { get; init; }

        public required IReadOnlyList<string> Tags { get; init; }

        public required int SortOrder { get; init; }

        public required string? Schema { get; init; }

        public required string? SeedSql { get; init; }

        public required string? Model { get; init; }

        public required string? PlanRulesJson { get; init; }

        public required string? MetricsJson { get; init; }

        public required DateTime CreatedAt { get; init; }

        public required DateTime? PublishedAt { get; init; }

        /// <summary>Set when this is a draft copy: the Published problem it will replace.</summary>
        public required Guid? DraftOfProblemId { get; init; }

        /// <summary>Set when this is a Published problem with unpublished edits: its draft copy.</summary>
        public required Guid? DraftId { get; init; }

        /// <summary>Send back as <c>If-Match</c> when saving.</summary>
        public required string ETag { get; init; }

        public required IReadOnlyList<TestResponse> Tests { get; init; }
    }

    /// <summary>A test as stored, hidden ones included (args / expected as JSON text for the tests grid).</summary>
    public sealed record TestResponse
    {
        public required Guid Id { get; init; }

        public required string Name { get; init; }

        public required int Order { get; init; }

        public required bool IsHidden { get; init; }

        public required string ArgsJson { get; init; }

        public required string? ExpectedJson { get; init; }

        public required string? ExpectedException { get; init; }

        public required CompareMode Compare { get; init; }

        public required int? TimeBudgetMs { get; init; }

        public required long? AllocBudgetBytes { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            // QY-01: straight into the Response (ETag formatted client-side in the final projection; tests added below).
            Response? problem = await db.Problems.AsNoTracking()
                .Where(p => p.Id == query.Id)
                .Select(p => new Response
                {
                    Id = p.Id,
                    Slug = p.Slug,
                    Title = p.Title,
                    Track = p.Track,
                    Difficulty = p.Difficulty,
                    GraderKind = p.GraderKind,
                    IsFree = p.IsFree,
                    Status = p.Status,
                    Version = p.Version,
                    Signature = p.Signature,
                    StatementMarkdown = p.StatementMarkdown,
                    StarterCode = p.StarterCode,
                    ReferenceSolution = p.ReferenceSolution,
                    Limits = new ProblemLimits(p.Limits.TimeoutSeconds, p.Limits.MemoryMb),
                    Tags = p.Tags,
                    SortOrder = p.SortOrder,
                    Schema = p.Schema,
                    SeedSql = p.SeedSql,
                    Model = p.Model,
                    PlanRulesJson = p.PlanRulesJson,
                    MetricsJson = p.MetricsJson,
                    CreatedAt = p.CreatedAt,
                    PublishedAt = p.PublishedAt,
                    DraftOfProblemId = p.DraftOfProblemId,
                    DraftId = db.Problems.Where(c => c.DraftOfProblemId == p.Id).Select(c => (Guid?)c.Id).FirstOrDefault(),
                    ETag = ProblemETag.Format(EF.Property<uint>(p, ProblemConfiguration.RowVersion)),
                    Tests = Array.Empty<TestResponse>()
                })
                .SingleOrDefaultAsync(cancellationToken);

            if (problem is null)
            {
                return Result.Failure<Response>(ProblemErrors.NotFoundById(query.Id));
            }

            List<TestResponse> tests = await db.TestCases.AsNoTracking()
                .Where(t => t.ProblemId == query.Id)
                .OrderBy(t => t.Order).ThenBy(t => t.Name)
                .Select(t => new TestResponse
                {
                    Id = t.Id,
                    Name = t.Name,
                    Order = t.Order,
                    IsHidden = t.IsHidden,
                    ArgsJson = t.ArgsJson,
                    ExpectedJson = t.ExpectedJson,
                    ExpectedException = t.ExpectedException,
                    Compare = t.Compare,
                    TimeBudgetMs = t.TimeBudgetMs,
                    AllocBudgetBytes = t.AllocBudgetBytes
                })
                .ToListAsync(cancellationToken);

            return problem with { Tests = tests };
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("problems/{id:guid}", async (
                Guid id,
                IQueryHandler<Query, Response> handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(id), cancellationToken)).Match(
                    problem =>
                    {
                        httpContext.Response.Headers.ETag = problem.ETag;
                        return Results.Ok(problem);
                    },
                    CustomResults.Problem))
            .WithName(nameof(GetProblemForEdit))
            .Produces<Response>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        }
    }
}
