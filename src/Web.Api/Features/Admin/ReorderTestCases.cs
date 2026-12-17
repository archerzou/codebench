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
/// <c>PUT /admin/problems/{id}/tests/order</c> with <c>{ "testIds": [...] }</c> — the tests grid's drag-to-reorder (3A.3) on a
/// <b>Draft</b>. The list must name every test of the problem exactly once (else 400 <c>TestCases.OrderMismatch</c>: the
/// grid was stale); positions become 0..n-1, which is also the order learners see the visible tests in.
/// </summary>
public static class ReorderTestCases
{
    public sealed record Request(IReadOnlyList<Guid> TestIds);

    public sealed record Command(Guid ProblemId, IReadOnlyList<Guid> TestIds) : ICommand;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.ProblemId).NotEmpty();
            RuleFor(c => c.TestIds).Cascade(CascadeMode.Stop).NotEmpty()
                .Must(ids => ids.Distinct().Count() == ids.Count).WithMessage("each test may appear only once");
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

            Dictionary<Guid, TestCase> tests = await db.TestCases
                .Where(t => t.ProblemId == command.ProblemId)
                .ToDictionaryAsync(t => t.Id, cancellationToken);

            if (tests.Count != command.TestIds.Count || !command.TestIds.All(tests.ContainsKey))
            {
                return Result.Failure(TestCaseErrors.OrderMismatch);
            }

            for (int i = 0; i < command.TestIds.Count; i++)
            {
                tests[command.TestIds[i]].MoveTo(i);
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result.Failure(TestCaseErrors.OrderMismatch);
            }

            await transaction.CommitAsync(cancellationToken);
            return Result.Success();
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPut("problems/{id:guid}/tests/order", async (
                Guid id,
                Request request,
                ICommandHandler<Command> handler,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id, request.TestIds), cancellationToken)).Match(Results.NoContent, CustomResults.Problem))
            .HasPermission(Permissions.TestsWrite)
            .WithName(nameof(ReorderTestCases))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
