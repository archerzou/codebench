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
using Web.Api.Features.Submissions;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>POST /admin/submissions/{id}/regrade</c> — grades the same code again (3A.6, <c>submissions:read-all</c>), e.g. after an
/// <c>InternalError</c> or a sandbox fix. A <b>new</b> submission (same user, kind and code) against the problem's
/// <b>current</b> live version, enqueued through the outbox like any other (MQ-01); the original keeps its verdict —
/// results are history and never change (DM-02). 202 with the new id to poll. The problem must still have a live bundle
/// (Published, or Archived for its last version); a Draft never had one → 409. A Submit regrade counts against the
/// learner's in-flight limit (<see cref="SubmissionLimits"/>, DM-09): with two already waiting → 409
/// <c>Submissions.TooManyInFlight</c>.
/// </summary>
public static class RegradeSubmission
{
    public sealed record Command(Guid SubmissionId) : ICommand<Response>;

    public sealed record Response(Guid Id);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.SubmissionId).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext db, IDateTimeProvider clock, ILogger<RegradeSubmission.Handler> logger)
        : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            var original = await db.Submissions.AsNoTracking()
                .Where(s => s.Id == command.SubmissionId)
                .Select(s => new { s.Id, s.UserId, s.ProblemId, s.Kind, s.Code })
                .SingleOrDefaultAsync(cancellationToken);
            if (original is null)
            {
                return Result.Failure<Response>(SubmissionErrors.NotFound(command.SubmissionId));
            }

            var problem = await db.Problems.AsNoTracking()
                .Where(p => p.Id == original.ProblemId)
                .Select(p => new { p.Slug, p.Status, p.Version, p.GraderKind, p.Limits.TimeoutSeconds, p.Limits.MemoryMb })
                .SingleAsync(cancellationToken);
            if (problem.Status == ProblemStatus.Draft || problem.Version < 1)
            {
                return Result.Failure<Response>(SubmissionErrors.NotRegradable(original.Id));
            }

            // A regraded Submit counts against the learner's in-flight limit like any other (DM-09, PR #63 review): count and
            // insert under the same per-user lock as CreateSubmission. Runs aren't limited.
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (original is { Kind: SubmissionKind.Submit, UserId: { } userId })
            {
                await db.Database.AcquireForTransactionAsync(SubmissionLimits.InFlightLockKey(userId), cancellationToken);
                if (await SubmissionLimits.InFlightAsync(db, userId, cancellationToken) >= SubmissionLimits.MaxInFlight)
                {
                    return Result.Failure<Response>(SubmissionErrors.TooManyInFlight(SubmissionLimits.MaxInFlight));
                }
            }

            DateTime now = clock.UtcNow;
            var regrade = Submission.Create(original.UserId, original.ProblemId, problem.Version, original.Kind, original.Code, now);
            var target = new GradingJob.ProblemTarget(problem.Slug, problem.Version, problem.GraderKind, problem.TimeoutSeconds, problem.MemoryMb);

            db.Submissions.Add(regrade);
            db.OutboxMessages.Add(GradingJob.For(regrade, target, now));
            await db.SaveChangesAsync(cancellationToken);   // submission + outbox row together (MQ-01)
            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation("Submission {SubmissionId} regraded as {RegradeId} against {Slug} v{Version}",
                original.Id, regrade.Id, problem.Slug, problem.Version);
            return new Response(regrade.Id);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPost("submissions/{id:guid}/regrade", async (Guid id, ICommandHandler<Command, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id), cancellationToken)).Match(
                    regrade => Results.Accepted($"/admin/submissions/{regrade.Id}", regrade),
                    CustomResults.Problem))
            .HasPermission(Permissions.SubmissionsReadAll)
            .WithIdempotency()
            .WithName(nameof(RegradeSubmission))
            .Produces<Response>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
