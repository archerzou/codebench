using FluentValidation;
using Microsoft.EntityFrameworkCore;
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
/// <c>POST /admin/problems</c> — a new problem as a <b>Draft</b> (version 0, invisible to learners until published, 3A.4).
/// Tests are added separately (3A.3). 201 with <c>Location</c> and the <c>ETag</c> for the first <c>UpdateProblem</c>;
/// a slug already in use → 409 <c>Problems.SlugTaken</c> (also when a concurrent create wins the unique index).
/// </summary>
public static class CreateProblem
{
    public sealed record Command(ProblemContent Content) : ICommand<Response>;

    public sealed record Response(Guid Id, string ETag);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Content).NotNull().SetValidator(new ProblemContentValidator());
        }
    }

    internal sealed class Handler(ApplicationDbContext db, IDateTimeProvider clock) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            string slug = command.Content.Slug;
            if (await db.Problems.AnyAsync(p => p.Slug == slug, cancellationToken))
            {
                return Result.Failure<Response>(ProblemErrors.SlugTaken(slug));
            }

            var problem = Problem.CreateDraft(command.Content, clock.UtcNow);
            db.Problems.Add(problem);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Result.Failure<Response>(ProblemErrors.SlugTaken(slug));
            }

            return new Response(problem.Id, ProblemETag.Format(ProblemETag.Of(db, problem)));
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPost("problems", async (
                ProblemContent request,
                ICommandHandler<Command, Response> handler,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(request), cancellationToken)).Match(
                    created =>
                    {
                        httpContext.Response.Headers.ETag = created.ETag;
                        return Results.Created($"/admin/problems/{created.Id}", created);
                    },
                    CustomResults.Problem))
            .HasPermission(Permissions.ProblemsWrite)
            .WithName(nameof(CreateProblem))
            .Produces<Response>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
