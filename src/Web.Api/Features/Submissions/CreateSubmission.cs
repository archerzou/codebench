using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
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
/// <c>POST /submissions</c> — grade the signed-in user's code against <b>all</b> tests of the published version (guide 02
/// §5). At most <see cref="MaxInFlight"/> Submits per user wait for a verdict at once, checked under a
/// per-user advisory lock so concurrent requests can't overshoot it. The submission and its outbox row
/// are written in one <c>SaveChangesAsync</c> (MQ-01); the worker is reached only through the outbox. Returns 202 with
/// the submission to poll (EP-06). Disabled users are stopped by <c>submissions:create</c> (1.3).
/// </summary>
public static class CreateSubmission
{
    /// <summary>Pending or Running Submits allowed per user.</summary>
    public const int MaxInFlight = 2;

    /// <summary>The advisory-lock key that serialises one user's in-flight check + insert.</summary>
    public static string InFlightLockKey(Guid userId) => $"submissions:in-flight:{userId}";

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
            if (!userContext.TryGetUserId(out Guid userId))
            {
                return Result.Failure<Guid>(UserErrors.NotProvisioned);
            }

            var problem = await db.Problems.AsNoTracking()
                .Where(p => p.Id == command.ProblemId && p.Status == ProblemStatus.Published)
                .Select(p => new { p.Id, p.Slug, p.Version, p.GraderKind, p.IsFree, p.Limits.TimeoutSeconds, p.Limits.MemoryMb })
                .SingleOrDefaultAsync(cancellationToken);

            if (problem is null)
            {
                return Result.Failure<Guid>(ProblemErrors.NotFoundById(command.ProblemId));
            }

            // A Pro problem the caller can't open is as invisible here as in GetProblem (EP-02).
            if (!problem.IsFree && !await ProblemAccess.CanOpenProAsync(db, userContext, permissionProvider, cancellationToken))
            {
                return Result.Failure<Guid>(ProblemErrors.NotFoundById(command.ProblemId));
            }

            // Count and insert under one per-user lock: without it, two concurrent requests both count 1 and both insert
            // (3 in flight). Competing requests wait here, then count the committed rows. Released at commit/rollback.
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.AcquireForTransactionAsync(InFlightLockKey(userId), cancellationToken);

            int inFlight = await db.Submissions.CountAsync(
                s => s.UserId == userId &&
                     s.Kind == SubmissionKind.Submit &&
                     (s.Status == SubmissionStatus.Pending || s.Status == SubmissionStatus.Running),
                cancellationToken);
            if (inFlight >= MaxInFlight)
            {
                return Result.Failure<Guid>(SubmissionErrors.TooManyInFlight(MaxInFlight));
            }

            DateTime now = clock.UtcNow;
            var submission = Submission.Create(userId, problem.Id, problem.Version, SubmissionKind.Submit, command.Code, now);
            var target = new GradingJob.ProblemTarget(problem.Slug, problem.Version, problem.GraderKind, problem.TimeoutSeconds, problem.MemoryMb);

            db.Submissions.Add(submission);
            db.OutboxMessages.Add(GradingJob.For(submission, target, now));
            await db.SaveChangesAsync(cancellationToken);   // submission + outbox row together (MQ-01)
            await transaction.CommitAsync(cancellationToken);

            return submission.Id;
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("submissions", async (Request request, ICommandHandler<Command, Guid> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(request.ProblemId, request.Code), cancellationToken))
                    .Match(id => Results.Accepted($"/submissions/{id}", new Response(id)), CustomResults.Problem))
            .HasPermission(Permissions.SubmissionsCreate)
            .WithIdempotency()
            .RequireRateLimiting(RateLimitingPolicies.Submissions)
            .WithName(nameof(CreateSubmission))
            .Produces<Response>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status429TooManyRequests)
            .WithTags(Tags.Submissions);
        }
    }
}
