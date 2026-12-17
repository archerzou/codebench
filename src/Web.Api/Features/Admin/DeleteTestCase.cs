using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>DELETE /admin/problems/{id}/tests/{testId}</c> — removes one test from a <b>Draft</b> (3A.3). The others keep their
/// positions (gaps are fine; <c>ReorderTestCases</c> renumbers). "At least one visible test" is checked at Publish (3A.4),
/// not here, so an author can replace the last example.
/// </summary>
public static class DeleteTestCase
{
    public sealed record Command(Guid ProblemId, Guid TestId) : ICommand;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.ProblemId).NotEmpty();
            RuleFor(c => c.TestId).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext db) : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            Result editable = await EditableDraft.LockAsync(db, command.ProblemId, cancellationToken);
            if (editable.IsFailure)
            {
                return editable;
            }

            TestCase? test = await db.TestCases.SingleOrDefaultAsync(
                t => t.Id == command.TestId && t.ProblemId == command.ProblemId, cancellationToken);
            if (test is null)
            {
                return Result.Failure(TestCaseErrors.NotFound(command.TestId));
            }

            db.TestCases.Remove(test);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result.Failure(TestCaseErrors.NotFound(command.TestId));
            }

            await transaction.CommitAsync(cancellationToken);
            return Result.Success();
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapDelete("problems/{id:guid}/tests/{testId:guid}", async (
                Guid id,
                Guid testId,
                ICommandHandler<Command> handler,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id, testId), cancellationToken)).Match(Results.NoContent, CustomResults.Problem))
            .HasPermission(Permissions.TestsWrite)
            .WithName(nameof(DeleteTestCase))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
