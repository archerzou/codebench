using Microsoft.Extensions.Caching.Hybrid;
using Web.Api.Authorization;
using Web.Api.Database;
using Web.Api.Features.Users;
using Web.Api.UnitTests.Abstractions;

namespace Web.Api.UnitTests.Authorization;

public sealed class PermissionProviderTests : BaseHandlerTest
{
    private static readonly DateTime CreatedAt = new(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);

    private static async Task<User> AddUserAsync(ApplicationDbContext db, string externalId, Role role, bool disabled = false)
    {
        var user = User.Create(externalId, $"{externalId}@example.com", role, CreatedAt);
        if (disabled)
        {
            user.Disable();
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();

        return user;
    }

    private static async Task SeedMatrixAsync(ApplicationDbContext db)
    {
        db.RolePermissions.AddRange(RolePermissionMatrix.Rows.Select(row => RolePermission.Create(row.Role, row.Permission)));
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(Role.Learner)]
    [InlineData(Role.Author)]
    [InlineData(Role.Admin)]
    public async Task GetForExternalIdAsync_Should_ReturnRolePermissions_When_UserIsActive(Role role)
    {
        using ApplicationDbContext db = CreateDbContext();
        await SeedMatrixAsync(db);
        await AddUserAsync(db, "user_active", role);
        var provider = new PermissionProvider(db, CreateCache());

        IReadOnlySet<string> permissions = await provider.GetForExternalIdAsync("user_active");

        permissions.ShouldBe(RolePermissionMatrix.ByRole[role], ignoreOrder: true);
    }

    [Fact]
    public async Task GetForExternalIdAsync_Should_ReturnNone_When_UserIsDisabled()
    {
        using ApplicationDbContext db = CreateDbContext();
        await SeedMatrixAsync(db);
        await AddUserAsync(db, "user_disabled", Role.Admin, disabled: true);
        var provider = new PermissionProvider(db, CreateCache());

        IReadOnlySet<string> permissions = await provider.GetForExternalIdAsync("user_disabled");

        permissions.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetForExternalIdAsync_Should_NotCacheUnknownUser_When_ProvisionedLater()
    {
        using ApplicationDbContext db = CreateDbContext();
        await SeedMatrixAsync(db);
        var provider = new PermissionProvider(db, CreateCache());

        (await provider.GetForExternalIdAsync("user_later")).ShouldBeEmpty();

        await AddUserAsync(db, "user_later", Role.Learner);

        (await provider.GetForExternalIdAsync("user_later")).ShouldBe(RolePermissionMatrix.ByRole[Role.Learner], ignoreOrder: true);
    }

    [Fact]
    public async Task GetForExternalIdAsync_Should_ServeCachedSet_When_RoleChangesUntilKeyIsRemoved()
    {
        using ApplicationDbContext db = CreateDbContext();
        await SeedMatrixAsync(db);
        User user = await AddUserAsync(db, "user_promoted", Role.Learner);
        HybridCache cache = CreateCache();
        var provider = new PermissionProvider(db, cache);
        (await provider.GetForExternalIdAsync("user_promoted")).ShouldNotContain(Permissions.AdminAccess);

        user.ChangeRole(Role.Admin);
        await db.SaveChangesAsync();

        // Cached for 5 minutes: callers that change a role must invalidate the user (QY-05).
        (await provider.GetForExternalIdAsync("user_promoted")).ShouldNotContain(Permissions.AdminAccess);

        await PermissionCacheKeys.InvalidateAsync(cache, "user_promoted", CancellationToken.None);
        (await provider.GetForExternalIdAsync("user_promoted")).ShouldContain(Permissions.AdminAccess);
    }

    [Fact]
    public async Task GetForExternalIdAsync_Should_IgnoreALateStaleFill_When_TheUserWasInvalidatedMeanwhile()
    {
        // PR #63 review: a lookup that read the old role before a demotion writes after the invalidation. It lands under the
        // old generation's key, which no later lookup reads, so the demotion holds.
        using ApplicationDbContext db = CreateDbContext();
        await SeedMatrixAsync(db);
        User user = await AddUserAsync(db, "user_demoted", Role.Admin);
        HybridCache cache = CreateCache();
        var provider = new PermissionProvider(db, cache);
        (await provider.GetForExternalIdAsync("user_demoted")).ShouldContain(Permissions.AdminAccess);
        string oldGeneration = await cache.GetOrCreateAsync(
            PermissionCacheKeys.GenerationKey("user_demoted"), _ => ValueTask.FromResult("unexpected"));

        user.ChangeRole(Role.Learner);
        await db.SaveChangesAsync();
        await PermissionCacheKeys.InvalidateAsync(cache, "user_demoted", CancellationToken.None);
        await cache.SetAsync(PermissionCacheKeys.ForUser("user_demoted", oldGeneration), new[] { Permissions.AdminAccess }, tags: PermissionCacheKeys.Tags);   // the late write

        (await provider.GetForExternalIdAsync("user_demoted")).ShouldNotContain(Permissions.AdminAccess);
    }
}
