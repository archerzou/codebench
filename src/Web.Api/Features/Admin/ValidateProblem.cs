using CodeBench.Contracts;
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
using Web.Api.Messaging;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>POST /admin/problems/{id}/validate</c> — runs the draft's <b>reference solution</b> through the real worker and sandbox
/// against all its tests (3A.4, guide 09 "Validate before publish"). 202 with <c>Location: /admin/problems/{id}/validation</c>
/// to poll (time and allocations per test, for setting budgets at ~2–3× the reference's median).
/// <list type="number">
/// <item>Under the problem's <see cref="ProblemLock"/>: a Draft with at least one test.</item>
/// <item>The draft's bundle goes to the object store under its content-addressed key
/// (<c>{slug}/validate-{fingerprint}</c>) — hidden tests travel only to the sandbox, as for learners.</item>
/// <item>The <see cref="ProblemValidation"/> and its outbox row (<c>jobs.submissions.created</c>, all tests, the bundle key)
/// are saved together (MQ-01). The worker answers on <c>results.graded</c>; <c>GradeResultRecorder</c> records it.</item>
/// </list>
/// </summary>
public static class ValidateProblem
{
    public sealed record Command(Guid ProblemId) : ICommand<Response>;

    public sealed record Response(Guid ValidationId, string Fingerprint);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.ProblemId).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext db, ProblemBundlePublisher bundles, IDateTimeProvider clock)
        : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            Result editable = await EditableDraft.LockAsync(db, command.ProblemId, cancellationToken);
            if (editable.IsFailure)
            {
                return Result.Failure<Response>(editable.Error);
            }

            Problem? problem = await db.Problems.AsNoTracking().SingleOrDefaultAsync(p => p.Id == command.ProblemId, cancellationToken);
            if (problem is null)
            {
                return Result.Failure<Response>(ProblemErrors.NotFoundById(command.ProblemId));
            }

            List<TestCase> tests = await db.TestCases.AsNoTracking()
                .Where(t => t.ProblemId == problem.Id)
                .OrderBy(t => t.Order)
                .ToListAsync(cancellationToken);
            if (tests.Count == 0)
            {
                return Result.Failure<Response>(ProblemErrors.NoTests(problem.Slug));
            }

            ProblemFingerprint.Snapshot snapshot = ProblemFingerprint.Of(problem, tests);
            string bundleKey = Buckets.ValidationBundleKey(problem.Slug, snapshot.Fingerprint);
            await bundles.PublishValidationBundleAsync(snapshot.Bundle, bundleKey, cancellationToken);

            DateTime now = clock.UtcNow;
            var validation = ProblemValidation.Start(problem.Id, snapshot.Fingerprint, now);
            var job = new GradeRequested(
                validation.Id,
                problem.Slug,
                ProblemVersion: 0,
                problem.GraderKind.ToWireName(),
                IncludeHidden: true,
                snapshot.Code,
                problem.Limits.TimeoutSeconds,
                problem.Limits.MemoryMb,
                bundleKey);

            db.ProblemValidations.Add(validation);
            db.OutboxMessages.Add(OutboxMessage.Create(Subjects.SubmissionsCreated, job, now));
            try
            {
                await db.SaveChangesAsync(cancellationToken);   // validation + outbox row together (MQ-01)
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                // An archive discarded this draft copy meanwhile (it holds the original's lock, not the copy's): gone, not 500.
                return Result.Failure<Response>(ProblemErrors.NotFoundById(command.ProblemId));
            }

            await transaction.CommitAsync(cancellationToken);

            return new Response(validation.Id, snapshot.Fingerprint);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPost("problems/{id:guid}/validate", async (Guid id, ICommandHandler<Command, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id), cancellationToken)).Match(
                    started => Results.Accepted($"/admin/problems/{id}/validation", started),
                    CustomResults.Problem))
            .HasPermission(Permissions.ProblemsWrite)
            .WithIdempotency()
            .RequireRateLimiting(RateLimitingPolicies.Submissions)
            .WithName(nameof(ValidateProblem))
            .Produces<Response>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status429TooManyRequests);
        }
    }
}
