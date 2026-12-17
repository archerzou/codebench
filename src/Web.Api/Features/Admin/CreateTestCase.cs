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
/// <c>POST /admin/problems/{id}/tests</c> — appends a data-driven test to a <b>Draft</b> (3A.3; a Published problem's tests
/// change through its draft copy → 409 <c>Problems.NotEditable</c>). 201 with <c>Location</c>; a name already used in this
/// problem → 409 <c>TestCases.NameTaken</c> (results are matched by name).
/// </summary>
public static class CreateTestCase
{
    public sealed record Command(Guid ProblemId, TestCaseContent Content) : ICommand<Response>;

    public sealed record Response(Guid Id, int Order);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.ProblemId).NotEmpty();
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

            string name = command.Content.Name;
            if (await db.TestCases.AnyAsync(t => t.ProblemId == command.ProblemId && t.Name == name, cancellationToken))
            {
                return Result.Failure<Response>(TestCaseErrors.NameTaken(name));
            }

            int? last = await db.TestCases
                .Where(t => t.ProblemId == command.ProblemId)
                .Select(t => (int?)t.Order)
                .MaxAsync(cancellationToken);

            var test = TestCase.Create(command.ProblemId, last is { } max ? max + 1 : 0, command.Content);
            db.TestCases.Add(test);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Result.Failure<Response>(TestCaseErrors.NameTaken(name));
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                // The draft was deleted (or discarded by an archive) meanwhile.
                return Result.Failure<Response>(ProblemErrors.NotFoundById(command.ProblemId));
            }

            await transaction.CommitAsync(cancellationToken);
            return new Response(test.Id, test.Order);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPost("problems/{id:guid}/tests", async (
                Guid id,
                TestCaseContent request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id, request), cancellationToken)).Match(
                    created => Results.Created($"/admin/problems/{id}/tests/{created.Id}", created),
                    CustomResults.Problem))
            .HasPermission(Permissions.TestsWrite)
            .WithName(nameof(CreateTestCase))
            .Produces<Response>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
