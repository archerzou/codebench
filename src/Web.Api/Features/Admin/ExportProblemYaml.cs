using System.Data;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Database.Seeding;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/problems/{id}/export</c> — the problem and all its tests as a <c>problem.yaml</c> download in the seed format
/// (3A.5, <see cref="ProblemDefinitionWriter"/>). <c>ImportProblemYaml</c>, and the seeder for a file dropped into
/// <c>problems/&lt;slug&gt;/</c>, read it back to the same content. Includes the reference solution and hidden tests —
/// admin routes are QY-04's only exception — so treat the file like the problem itself.
/// </summary>
public static class ExportProblemYaml
{
    public sealed record Query(Guid Id) : IQuery<Response>;

    public sealed record Response(string Slug, string Yaml);

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            // One snapshot for both reads (PR #63 review): a publish commits content and tests together, and an export must
            // not pair v1's content with v2's tests (re-importing it would store that mix). Read-only: disposed, never committed.
            await using IDbContextTransaction? snapshot = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
                : null;

            // The writer needs every content field and test, so this loads the rows (no-tracking) instead of a projection.
            Problem? problem = await db.Problems.AsNoTracking().SingleOrDefaultAsync(p => p.Id == query.Id, cancellationToken);
            if (problem is null)
            {
                return Result.Failure<Response>(ProblemErrors.NotFoundById(query.Id));
            }

            List<TestCase> tests = await db.TestCases.AsNoTracking()
                .Where(t => t.ProblemId == query.Id)
                .OrderBy(t => t.Order)
                .ToListAsync(cancellationToken);

            return new Response(problem.Slug, ProblemDefinitionWriter.Write(problem, tests));
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("problems/{id:guid}/export", async (Guid id, IQueryHandler<Query, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(id), cancellationToken)).Match(
                    export => Results.File(Encoding.UTF8.GetBytes(export.Yaml), "application/yaml", $"{export.Slug}.problem.yaml"),
                    CustomResults.Problem))
            .WithName(nameof(ExportProblemYaml))
            .Produces(StatusCodes.Status200OK, contentType: "application/yaml")
            .ProducesProblem(StatusCodes.Status404NotFound);
        }
    }
}
