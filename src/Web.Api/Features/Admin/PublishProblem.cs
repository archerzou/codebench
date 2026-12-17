using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Hybrid;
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
/// <c>POST /admin/problems/{id}/publish</c> — puts a validated Draft live (3A.4, guide 09 "Publish flow").
/// <list type="number">
/// <item>Under <see cref="ProblemLock"/> (and the original's lock for a draft copy), so no test edit, archive or copy
/// creation interleaves.</item>
/// <item>Refuses (409) unless: at least one visible test, and the latest validation <b>passed for exactly this draft</b>
/// (<see cref="ProblemFingerprint"/>: content, tests and reference) — <c>Problems.NotValidated</c> says why not.</item>
/// <item>An unpublished draft: <c>Version</c> 0 → 1, Published. A <b>draft copy</b>: its content and tests replace its
/// original's (same id and slug, <c>Version + 1</c>) and the copy is deleted (its validations cascade).</item>
/// <item>The bundle <c>{slug}/v{n}</c> is written <b>before</b> the commit (a NATS failure aborts the publish; nothing goes
/// live without its bundle), then <c>problems:*</c> is cleared.</item>
/// </list>
/// The row-version token still applies at save: an edit of the draft's content that landed after the checks → 409
/// <c>Problems.VersionMismatch</c>. Audit rows come from the 3A.6 interceptor (every Problem change).
/// </summary>
public static class PublishProblem
{
    public sealed record Command(Guid ProblemId) : ICommand<Response>;

    /// <param name="Id">The published problem — for a draft copy, its original.</param>
    public sealed record Response(Guid Id, string Slug, int Version);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.ProblemId).NotEmpty();
        }
    }

    internal sealed class Handler(
        ApplicationDbContext db,
        ProblemBundlePublisher bundles,
        HybridCache cache,
        IDateTimeProvider clock,
        ILogger<PublishProblem.Handler> logger)
        : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.AcquireForTransactionAsync(ProblemLock.Key(command.ProblemId), cancellationToken);

            Problem? draft = await db.Problems.SingleOrDefaultAsync(p => p.Id == command.ProblemId, cancellationToken);
            if (draft is null)
            {
                return Result.Failure<Response>(ProblemErrors.NotFoundById(command.ProblemId));
            }

            if (draft.Status != ProblemStatus.Draft)
            {
                return Result.Failure<Response>(draft.Status == ProblemStatus.Archived
                    ? ProblemErrors.CannotPublishArchived(draft.Slug)
                    : ProblemErrors.AlreadyPublished(draft.Slug));
            }

            Problem? original = null;
            if (draft.DraftOfProblemId is { } originalId)
            {
                // Always copy-lock, then original-lock; nothing takes them the other way round, so no deadlock.
                await db.Database.AcquireForTransactionAsync(ProblemLock.Key(originalId), cancellationToken);
                original = await db.Problems.SingleAsync(p => p.Id == originalId, cancellationToken);
            }

            List<TestCase> tests = await db.TestCases
                .Where(t => t.ProblemId == draft.Id)
                .OrderBy(t => t.Order)
                .ToListAsync(cancellationToken);

            Result ready = await EnsureValidatedAsync(draft, tests, cancellationToken);
            if (ready.IsFailure)
            {
                return Result.Failure<Response>(ready.Error);
            }

            DateTime now = clock.UtcNow;
            Problem published = original ?? draft;
            Result applied = original is null ? draft.Publish(now) : original.PublishDraftCopy(draft, now);
            if (applied.IsFailure)
            {
                return Result.Failure<Response>(applied.Error);
            }

            try
            {
                if (original is not null)
                {
                    await MoveCopyOntoOriginalAsync(draft, original, tests, cancellationToken);
                }

                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The draft's content was saved after we loaded it: what we validated isn't what we'd publish.
                return Result.Failure<Response>(ProblemErrors.VersionMismatch(draft.Id));
            }

            string key = await bundles.PublishNewVersionAsync(published.Id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await cache.RemoveByTagAsync(ProblemCacheKeys.Tag, cancellationToken);

            logger.LogInformation("Problem {Slug} published as version {Version} (bundle {BundleKey})", published.Slug, published.Version, key);
            return new Response(published.Id, published.Slug, published.Version);
        }

        private async Task<Result> EnsureValidatedAsync(Problem draft, List<TestCase> tests, CancellationToken cancellationToken)
        {
            if (!tests.Any(t => !t.IsHidden))
            {
                return Result.Failure(ProblemErrors.NoVisibleTest(draft.Slug));
            }

            var latest = await db.ProblemValidations.AsNoTracking()
                .Where(v => v.ProblemId == draft.Id)
                .OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id)
                .Select(v => new { v.Fingerprint, v.Status })
                .FirstOrDefaultAsync(cancellationToken);

            string? reason;
            if (latest is null)
            {
                reason = "it has never been validated";
            }
            else if (!string.Equals(latest.Fingerprint, ProblemFingerprint.Of(draft, tests).Fingerprint, StringComparison.Ordinal))
            {
                reason = "it changed since the last validation";
            }
            else
            {
                reason = latest.Status switch
                {
                    ProblemValidationStatus.Pending => "its validation is still running",
                    ProblemValidationStatus.Failed => "its last validation failed",
                    _ => null
                };
            }

            return reason is null ? Result.Success() : Result.Failure(ProblemErrors.NotValidated(draft.Slug, reason));
        }

        /// <summary>The copy's tests replace the original's; then the copy goes (its tests and validations cascade).</summary>
        private async Task MoveCopyOntoOriginalAsync(Problem copy, Problem original, List<TestCase> copyTests, CancellationToken cancellationToken)
        {
            List<TestCase> live = await db.TestCases.Where(t => t.ProblemId == original.Id).ToListAsync(cancellationToken);
            db.TestCases.RemoveRange(live);
            await db.SaveChangesAsync(cancellationToken);   // the old names are gone before the copy's (same names) arrive

            db.TestCases.AddRange(copyTests.Select(t => t.CopyTo(original.Id)));
            db.Problems.Remove(copy);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPost("problems/{id:guid}/publish", async (Guid id, ICommandHandler<Command, Response> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id), cancellationToken)).Match(Results.Ok, CustomResults.Problem))
            .HasPermission(Permissions.ProblemsPublish)
            .WithName(nameof(PublishProblem))
            .Produces<Response>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
