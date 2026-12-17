using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
            // Serialised with UpdateProblem's draft-copy creation on the same lock, then loaded under it: a copy created
            // just before is found and deleted, and one requested now waits and then sees Archived (ProblemLock).
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.AcquireForTransactionAsync(ProblemLock.Key(command.Id), cancellationToken);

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
                // Its tests through the tracker too, so each deletion is audited (the FK would cascade them silently).
                db.TestCases.RemoveRange(await db.TestCases.Where(t => t.ProblemId == draftCopy.Id).ToListAsync(cancellationToken));
                db.Problems.Remove(draftCopy);
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The draft copy was saved or deleted after we loaded it (its xmin moved): don't delete on stale state.
                return Result.Failure(ProblemErrors.VersionMismatch(problem.Id));
            }

            await transaction.CommitAsync(cancellationToken);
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
