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
using Web.Api.Database.Configurations;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>PUT /admin/problems/{id}</c> with <c>If-Match: "&lt;etag&gt;"</c> — saves an author's edit (3A.2).
/// <list type="bullet">
/// <item><b>Draft</b> (unpublished, or a draft copy): content replaced in place. A stale <c>If-Match</c> → 409
/// <c>Problems.VersionMismatch</c>, checked on load and again by the <c>xmin</c> concurrency token at save, so two
/// editors can't silently overwrite each other (DM-07).</item>
/// <item><b>Published</b>: never changed in place (DM-08). The edit becomes its <b>draft copy</b> (content + a copy
/// of every test); the response's <c>id</c> is the copy's, and the editor continues there. A second copy → 409
/// <c>Problems.DraftExists</c>. Learners keep seeing the published version until 3A.4 publishes the copy.</item>
/// <item><b>Archived</b>: 409 <c>Problems.NotEditable</c>.</item>
/// </list>
/// The slug of a problem that was ever published is fixed (400 <c>Problems.SlugLocked</c>). No cache to clear: learners
/// only ever read Published content, which this never changes.
/// </summary>
public static class UpdateProblem
{
    public sealed record Command(Guid Id, uint? ExpectedVersion, ProblemContent Content) : ICommand<Response>;

    /// <param name="Id">The problem that now holds the edit — the route id, or the new draft copy's id.</param>
    /// <param name="ETag">For the next save of <paramref name="Id"/>.</param>
    /// <param name="DraftOfProblemId">Set when <paramref name="Id"/> is a draft copy.</param>
    public sealed record Response(Guid Id, string ETag, Guid? DraftOfProblemId);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Id).NotEmpty();
            RuleFor(c => c.ExpectedVersion).NotNull()
                .WithMessage("Send the problem's ETag (from GET /admin/problems/{id}) in an If-Match header.");
            RuleFor(c => c.Content).NotNull().SetValidator(new ProblemContentValidator());
        }
    }

    internal sealed class Handler(ApplicationDbContext db, IDateTimeProvider clock) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            Problem? problem = await db.Problems.SingleOrDefaultAsync(p => p.Id == command.Id, cancellationToken);
            if (problem is null)
            {
                return Result.Failure<Response>(ProblemErrors.NotFoundById(command.Id));
            }

            uint expected = command.ExpectedVersion!.Value;
            if (ProblemETag.Of(db, problem) != expected)
            {
                return Result.Failure<Response>(ProblemErrors.VersionMismatch(problem.Id));
            }

            return problem.Status == ProblemStatus.Published
                ? await CreateDraftCopyAsync(problem, expected, command.Content, cancellationToken)
                : await UpdateDraftAsync(problem, expected, command.Content, cancellationToken);
        }

        private async Task<Result<Response>> UpdateDraftAsync(
            Problem problem, uint expected, ProblemContent content, CancellationToken cancellationToken)
        {
            // Domain guards first (Archived → NotEditable, a copy's slug → SlugLocked), so they win over SlugTaken.
            string previousSlug = problem.Slug;
            Result updated = problem.Update(content);
            if (updated.IsFailure)
            {
                return Result.Failure<Response>(updated.Error);
            }

            if (!string.Equals(content.Slug, previousSlug, StringComparison.Ordinal) &&
                await db.Problems.AnyAsync(p => p.Slug == content.Slug && p.Id != problem.Id, cancellationToken))
            {
                return Result.Failure<Response>(ProblemErrors.SlugTaken(content.Slug));
            }

            // The UPDATE runs `WHERE xmin = expected`: a save that landed after our load makes it affect no row.
            db.Entry(problem).Property<uint>(ProblemConfiguration.RowVersion).OriginalValue = expected;
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result.Failure<Response>(ProblemErrors.VersionMismatch(problem.Id));
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Result.Failure<Response>(ProblemErrors.SlugTaken(content.Slug));
            }

            return new Response(problem.Id, ProblemETag.Format(ProblemETag.Of(db, problem)), problem.DraftOfProblemId);
        }

        private async Task<Result<Response>> CreateDraftCopyAsync(
            Problem published, uint expected, ProblemContent content, CancellationToken cancellationToken)
        {
            // Serialised with ArchiveProblem on the original's lock, and the original re-read under it: an archive that
            // committed since our load is seen here (→ NotEditable), and one that starts now waits and then deletes the
            // copy. Without it the copy could outlive the archive.
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.AcquireForTransactionAsync(ProblemLock.Key(published.Id), cancellationToken);
            await db.Entry(published).ReloadAsync(cancellationToken);

            Result<Problem> copied = published.CreateDraftCopy(content, clock.UtcNow);
            if (copied.IsFailure)
            {
                return Result.Failure<Response>(copied.Error);
            }

            if (ProblemETag.Of(db, published) != expected)
            {
                return Result.Failure<Response>(ProblemErrors.VersionMismatch(published.Id));
            }

            Guid? existing = await db.Problems
                .Where(c => c.DraftOfProblemId == published.Id)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (existing is { } draftId)
            {
                return Result.Failure<Response>(ProblemErrors.DraftExists(published.Slug, draftId));
            }

            Problem copy = copied.Value;
            List<TestCase> tests = await db.TestCases.AsNoTracking()
                .Where(t => t.ProblemId == published.Id)
                .ToListAsync(cancellationToken);

            db.Problems.Add(copy);
            db.TestCases.AddRange(tests.Select(t => t.CopyTo(copy.Id)));

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A concurrent edit created the copy first (unique index on draft_of_problem_id): name the winner.
                db.ChangeTracker.Clear();
                Guid winner = await db.Problems
                    .Where(c => c.DraftOfProblemId == published.Id)
                    .Select(c => c.Id)
                    .FirstOrDefaultAsync(cancellationToken);
                return Result.Failure<Response>(ProblemErrors.DraftExists(published.Slug, winner));
            }

            await transaction.CommitAsync(cancellationToken);
            return new Response(copy.Id, ProblemETag.Format(ProblemETag.Of(db, copy)), published.Id);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPut("problems/{id:guid}", async (
                Guid id,
                ProblemContent request,
                HttpContext httpContext,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                // A missing or unreadable If-Match becomes null → 400 from the validator, with a message saying what to send.
                uint? expected = ProblemETag.TryParse(httpContext.Request.Headers.IfMatch, out uint version) ? version : null;

                return (await handler.Handle(new Command(id, expected, request), cancellationToken)).Match(
                    saved =>
                    {
                        httpContext.Response.Headers.ETag = saved.ETag;
                        return Results.Ok(saved);
                    },
                    CustomResults.Problem);
            })
            .HasPermission(Permissions.ProblemsWrite)
            .WithName(nameof(UpdateProblem))
            .Produces<Response>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
