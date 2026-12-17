using Microsoft.Extensions.Caching.Hybrid;

namespace Web.Api.Authorization;

/// <summary>HybridCache keys and entry options for permissions (QY-05).</summary>
public static class PermissionCacheKeys
{
    /// <summary>On every permission entry: <c>RoleSeeder</c> clears them all when the matrix changes.</summary>
    public const string Tag = "permissions";

    public static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);

    public static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = Expiration,
        LocalCacheExpiration = Expiration
    };

    public static readonly IReadOnlyCollection<string> Tags = [Tag];

    /// <summary>A generation outlives the permission entries keyed by it; when it expires the next one starts fresh keys.</summary>
    public static readonly HybridCacheEntryOptions GenerationEntryOptions = new()
    {
        Expiration = TimeSpan.FromDays(1),
        LocalCacheExpiration = TimeSpan.FromDays(1)
    };

    /// <summary>
    /// <c>permissions:{externalId}#{generation}</c> — one user's permissions, valid for one generation of that user (PR #63 review).
    /// Read the generation (<see cref="GenerationKey"/>) <b>before</b> the database, so a lookup that started before a role
    /// change or a disable can only write its stale result under the old generation's key, which nobody reads any more.
    /// </summary>
    public static string ForUser(string externalId, string generation) => $"permissions:{externalId}#{generation}";

    /// <summary><c>generation:permissions:{externalId}</c> — outside the <c>permissions:</c> key space (a Clerk id can't collide).</summary>
    public static string GenerationKey(string externalId) => $"generation:permissions:{externalId}";

    /// <summary>
    /// After a change to the user's role, disabled flag or account (<c>ChangeUserRole</c>, <c>DisableUser</c>, the Clerk
    /// webhook): drops their generation, so the next request reads the database. Removing only the permissions key would
    /// let a lookup already in flight put the old permissions back for <see cref="Expiration"/> (QY-05).
    /// </summary>
    public static ValueTask InvalidateAsync(HybridCache cache, string externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cache);
        return cache.RemoveAsync(GenerationKey(externalId), cancellationToken);
    }
}
