using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;

namespace Web.Api.Features.Submissions;

/// <summary>
/// <c>POST /runs</c> — run code against the <b>visible</b> tests only (guide 02 §5). Anonymous for free problems (the run
/// has no owner and is read back by its id); a non-free problem needs a session (401) and Pro or staff access (else 404,
/// as in <c>GetProblem</c>). Same write path as a Submit: the run and its outbox row in one <c>SaveChangesAsync</c>
/// (MQ-01), 202 with the id to poll (EP-06), rate-limited per IP for anonymous callers and per user otherwise.
/// </summary>
public static class CreateRun
{
    public sealed record Request(Guid ProblemId, string Code);

    public sealed record Command(Guid ProblemId, string Code) : ICommand<Guid>;

    public sealed record Response(Guid Id);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.ProblemId).NotEmpty();
            RuleFor(c => c.Code).NotEmpty().MaximumLength(Submission.MaxCodeLength);
        }
    }

    internal sealed class Handler(
        ApplicationDbContext db,
        IUserContext userContext,
        PermissionProvider permissionProvider,
        IDateTimeProvider clock)
        : ICommandHandler<Command, Guid>
    {
        public async Task<Result<Guid>> Handle(Command command, CancellationToken cancellationToken)
        {
            Guid? userId = null;
            if (userContext.IsAuthenticated)
            {
                if (!userContext.TryGetUserId(out Guid signedInUserId))
                {
                    return Result.Failure<Guid>(UserErrors.NotProvisioned);
                }

                // Before anything is created: a signed-in run needs the same permission as a Submit (fails closed).
                IReadOnlySet<string> permissions = await permissionProvider.GetForExternalIdAsync(userContext.ExternalId, cancellationToken);
                if (!permissions.Contains(Permissions.SubmissionsCreate))
                {
                    return Result.Failure<Guid>(SubmissionErrors.NotAllowed);
                }

                userId = signedInUserId;   // a signed-in caller's run is theirs: only they can read it back
            }

            var problem = await db.Problems.AsNoTracking()
                .Where(p => p.Id == command.ProblemId && p.Status == ProblemStatus.Published)
                .Select(p => new { p.Id, p.Slug, p.Version, p.GraderKind, p.IsFree, p.Limits.TimeoutSeconds, p.Limits.MemoryMb })
                .SingleOrDefaultAsync(cancellationToken);

            if (problem is null)
            {
                return Result.Failure<Guid>(ProblemErrors.NotFoundById(command.ProblemId));
            }

            if (!problem.IsFree)
            {
                if (userId is null)
                {
                    return Result.Failure<Guid>(SubmissionErrors.SignInRequired);
                }

                if (!await ProblemAccess.CanOpenProAsync(db, userContext, permissionProvider, cancellationToken))
                {
                    return Result.Failure<Guid>(ProblemErrors.NotFoundById(command.ProblemId));
                }
            }

            DateTime now = clock.UtcNow;
            var run = Submission.Create(userId, problem.Id, problem.Version, SubmissionKind.Run, command.Code, now);
            var target = new GradingJob.ProblemTarget(problem.Slug, problem.Version, problem.GraderKind, problem.TimeoutSeconds, problem.MemoryMb);

            db.Submissions.Add(run);
            db.OutboxMessages.Add(GradingJob.For(run, target, now));
            await db.SaveChangesAsync(cancellationToken);   // one transaction: run + outbox row (MQ-01)

            return run.Id;
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            // Anonymous on purpose (EP-04): free problems are runnable without an account; the handler asks for a
            // session for anything else, and the rate limit is the abuse guard.
            app.MapPost("runs", async (Request request, ICommandHandler<Command, Guid> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(request.ProblemId, request.Code), cancellationToken))
                    .Match(id => Results.Accepted($"/submissions/{id}", new Response(id)), CustomResults.Problem))
            .AllowAnonymous()
            .WithIdempotency()
            .RequireRateLimiting(RateLimitingPolicies.AnonymousRuns)
            .WithName(nameof(CreateRun))
            .Produces<Response>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status429TooManyRequests)
            .WithTags(Tags.Submissions);
        }
    }
}
