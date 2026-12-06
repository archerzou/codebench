using Microsoft.EntityFrameworkCore;
using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Database;
using Web.Api.Features.Users;

namespace Web.Api.Features.Problems;

/// <summary>
/// Who may open a non-free (Pro) problem: an enabled Pro user, or staff holding <c>admin:access</c> (authors and admins
/// preview the content they manage). One rule for reading a problem (<c>GetProblem</c>) and for grading code against it
/// (<c>CreateRun</c>, <c>CreateSubmission</c>), so the two can't drift apart.
/// </summary>
internal static class ProblemAccess
{
    public static async Task<bool> CanOpenProAsync(
        ApplicationDbContext db,
        IUserContext userContext,
        PermissionProvider permissionProvider,
        CancellationToken cancellationToken)
    {
        if (!userContext.IsAuthenticated || !userContext.TryGetUserId(out Guid userId))
        {
            return false;
        }

        IReadOnlySet<string> permissions = await permissionProvider.GetForExternalIdAsync(userContext.ExternalId, cancellationToken);
        if (permissions.Contains(Permissions.AdminAccess))
        {
            return true;
        }

        return await db.Users.AnyAsync(u => u.Id == userId && u.Plan == Plan.Pro && !u.IsDisabled, cancellationToken);
    }
}
