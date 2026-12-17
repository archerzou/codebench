using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// Shared by the test-case slices (3A.3): a problem's tests change only while it is a <b>Draft</b> — an unpublished
/// problem or a draft copy (DM-08). Takes the problem's <see cref="ProblemLock"/> first (the caller has opened the
/// transaction), so the status read here can't change under the write; Publish (3A.4) takes the same lock.
/// </summary>
internal static class EditableDraft
{
    public static async Task<Result> LockAsync(ApplicationDbContext db, Guid problemId, CancellationToken cancellationToken)
    {
        await db.Database.AcquireForTransactionAsync(ProblemLock.Key(problemId), cancellationToken);

        var problem = await db.Problems.AsNoTracking()
            .Where(p => p.Id == problemId)
            .Select(p => new { p.Slug, p.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (problem is null)
        {
            return Result.Failure(ProblemErrors.NotFoundById(problemId));
        }

        return problem.Status == ProblemStatus.Draft
            ? Result.Success()
            : Result.Failure(ProblemErrors.NotEditable(problem.Slug, problem.Status));
    }
}
