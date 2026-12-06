using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Users;
using Web.Api.UnitTests.Problems;

namespace Web.Api.UnitTests.Submissions;

/// <summary>Callers and a fixed clock for the Submissions handler tests (in-memory database).</summary>
internal static class SubmissionTestData
{
    /// <summary>The handlers' "now": the same instant the problems in <c>ProblemTestData</c> were published.</summary>
    public static IDateTimeProvider Clock()
    {
        IDateTimeProvider clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns(ProblemTestData.Now);
        return clock;
    }

    public static IUserContext Anonymous()
    {
        IUserContext context = Substitute.For<IUserContext>();
        context.IsAuthenticated.Returns(false);
        context.TryGetUserId(out Arg.Any<Guid>()).Returns(false);
        context.ExternalId.Returns(_ => throw new UserContextUnavailableException());
        return context;
    }

    /// <summary>A signed-in caller whose local account hasn't been provisioned yet.</summary>
    public static IUserContext Unprovisioned()
    {
        IUserContext context = Substitute.For<IUserContext>();
        context.IsAuthenticated.Returns(true);
        context.ExternalId.Returns($"user_{Guid.NewGuid():N}");
        context.TryGetUserId(out Arg.Any<Guid>()).Returns(false);
        return context;
    }

    /// <summary>Saves a user (and the role matrix, once) and returns a context signed in as them.</summary>
    public static async Task<(User User, IUserContext Context)> SignedInAsync(
        ApplicationDbContext db, Role role = Role.Learner, Plan plan = Plan.Free, bool disabled = false)
    {
        if (!db.RolePermissions.Any())
        {
            db.RolePermissions.AddRange(RolePermissionMatrix.Rows.Select(r => RolePermission.Create(r.Role, r.Permission)));
        }

        var user = User.Create($"user_{Guid.NewGuid():N}", $"{Guid.NewGuid():N}@example.com", role, ProblemTestData.Now);
        user.ChangePlan(plan);
        if (disabled)
        {
            user.Disable();
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();

        IUserContext context = Substitute.For<IUserContext>();
        context.IsAuthenticated.Returns(true);
        context.ExternalId.Returns(user.ExternalId);
        context.UserId.Returns(user.Id);
        context.TryGetUserId(out Arg.Any<Guid>()).Returns(call => { call[0] = user.Id; return true; });
        return (user, context);
    }
}
