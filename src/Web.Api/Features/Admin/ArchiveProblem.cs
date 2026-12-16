using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>POST /admin/problems/{id}/archive</c> — takes a Published problem out of the catalog for good (idempotent; a Draft
/// → 409 <c>Problems.CannotArchiveDraft</c>, delete it instead). Its draft copy, if any, is deleted with it: an archived
/// problem can't be republished. Clears the <c>problems:*</c> caches (QY-05). Its bundles stay, so submissions already in
/// flight still grade against the version they were made for.
/// </summary>
public static class ArchiveProblem
{
    public sealed record Command(Guid Id) : ICommand;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Id).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext db, HybridCache cache) : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            Problem? problem = await db.Problems.SingleOrDefaultAsync(p => p.Id == command.Id, cancellationToken);
            if (problem is null)
            {
                return Result.Failure(ProblemErrors.NotFoundById(command.Id));
            }

            Result archived = problem.Archive();
            if (archived.IsFailure)
            {
                return archived;
            }

            Problem? draftCopy = await db.Problems.SingleOrDefaultAsync(c => c.DraftOfProblemId == problem.Id, cancellationToken);
            if (draftCopy is not null)
            {
                db.Problems.Remove(draftCopy);
            }

            await db.SaveChangesAsync(cancellationToken);
            await cache.RemoveByTagAsync(ProblemCacheKeys.Tag, cancellationToken);

            return Result.Success();
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPost("problems/{id:guid}/archive", async (Guid id, ICommandHandler<Command> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id), cancellationToken)).Match(Results.NoContent, CustomResults.Problem))
            .HasPermission(Permissions.ProblemsPublish)
            .WithName(nameof(ArchiveProblem))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
