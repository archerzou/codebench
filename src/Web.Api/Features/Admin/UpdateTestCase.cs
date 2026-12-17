using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>PUT /admin/problems/{id}/tests/{testId}</c> — replaces one test's content on a <b>Draft</b> (3A.3); its position stays
/// (<c>ReorderTestCases</c>). A test of another problem → 404; a name used by another test → 409 <c>TestCases.NameTaken</c>.
/// </summary>
public static class UpdateTestCase
{
    public sealed record Command(Guid ProblemId, Guid TestId, TestCaseContent Content) : ICommand<Response>;

    public sealed record Response(Guid Id, int Order);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.ProblemId).NotEmpty();
            RuleFor(c => c.TestId).NotEmpty();
            RuleFor(c => c.Content).NotNull().SetValidator(new TestCaseContentValidator());
        }
    }

    internal sealed class Handler(ApplicationDbContext db) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            Result editable = await EditableDraft.LockAsync(db, command.ProblemId, cancellationToken);
            if (editable.IsFailure)
            {
                return Result.Failure<Response>(editable.Error);
            }

            TestCase? test = await db.TestCases.SingleOrDefaultAsync(
                t => t.Id == command.TestId && t.ProblemId == command.ProblemId, cancellationToken);
            if (test is null)
            {
                return Result.Failure<Response>(TestCaseErrors.NotFound(command.TestId));
            }

            string name = command.Content.Name;
            if (!string.Equals(name, test.Name, StringComparison.Ordinal) &&
                await db.TestCases.AnyAsync(t => t.ProblemId == command.ProblemId && t.Name == name && t.Id != test.Id, cancellationToken))
            {
                return Result.Failure<Response>(TestCaseErrors.NameTaken(name));
            }

            test.Update(command.Content);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Deleted meanwhile (with its draft, which an archive or DeleteProblem can remove without this lock).
                return Result.Failure<Response>(TestCaseErrors.NotFound(command.TestId));
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Result.Failure<Response>(TestCaseErrors.NameTaken(name));
            }

            await transaction.CommitAsync(cancellationToken);
            return new Response(test.Id, test.Order);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPut("problems/{id:guid}/tests/{testId:guid}", async (
                Guid id,
                Guid testId,
                TestCaseContent request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id, testId, request), cancellationToken)).Match(Results.Ok, CustomResults.Problem))
            .HasPermission(Permissions.TestsWrite)
            .WithName(nameof(UpdateTestCase))
            .Produces<Response>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
