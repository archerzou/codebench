using Microsoft.EntityFrameworkCore;
using Web.Api.Database;

namespace Web.Api.Features.Submissions;

/// <summary>
/// The in-flight rule for Submits (guide 02 §5, DM-09), shared by every path that creates one — a learner's
/// <c>CreateSubmission</c> and an admin's <c>RegradeSubmission</c> — so neither can push a user past it. Count and insert under
/// <see cref="InFlightLockKey"/> (a transaction-scoped advisory lock), or concurrent requests all see the old count.
/// </summary>
internal static class SubmissionLimits
{
    /// <summary>Pending or Running Submits allowed per user.</summary>
    public const int MaxInFlight = 2;

    /// <summary>The advisory-lock key that serialises one user's in-flight check + insert.</summary>
    public static string InFlightLockKey(Guid userId) => $"submissions:in-flight:{userId}";

    /// <summary>The user's Submits still waiting for a verdict. Call under <see cref="InFlightLockKey"/>.</summary>
    public static Task<int> InFlightAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.Submissions.CountAsync(
            s => s.UserId == userId &&
                 s.Kind == SubmissionKind.Submit &&
                 (s.Status == SubmissionStatus.Pending || s.Status == SubmissionStatus.Running),
            cancellationToken);
}
