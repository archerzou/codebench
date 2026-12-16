using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>DELETE /admin/problems/{id}</c> — removes a <b>Draft</b> and its tests (the FK cascades). Deleting a draft copy
/// discards the unpublished edits; its Published original stays. Published / Archived problems are archived, never
/// deleted: submissions and bundles reference them (409 <c>Problems.CannotDelete</c>).
/// </summary>
public static class DeleteProblem
{
    public sealed record Command(Guid Id) : ICommand;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Id).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext db) : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            Problem? problem = await db.Problems.SingleOrDefaultAsync(p => p.Id == command.Id, cancellationToken);
            if (problem is null)
            {
                return Result.Failure(ProblemErrors.NotFoundById(command.Id));
            }

            Result deletable = problem.EnsureDeletable();
            if (deletable.IsFailure)
            {
                return deletable;
            }

            db.Problems.Remove(problem);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The DELETE checks xmin too: the draft was saved (or removed by an archive) after we loaded it.
                return Result.Failure(ProblemErrors.VersionMismatch(problem.Id));
            }

            return Result.Success();
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapDelete("problems/{id:guid}", async (Guid id, ICommandHandler<Command> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id), cancellationToken)).Match(Results.NoContent, CustomResults.Problem))
            .HasPermission(Permissions.ProblemsDelete)
            .WithName(nameof(DeleteProblem))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
