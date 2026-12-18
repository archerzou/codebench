using Microsoft.Extensions.Caching.Hybrid;

namespace Web.Api.Features.Admin;

/// <summary>HybridCache keys owned by the admin console (QY-05). Stats are invalidated by expiry only.</summary>
public static class AdminCacheKeys
{
    public static readonly TimeSpan StatsExpiration = TimeSpan.FromSeconds(60);

    public static readonly HybridCacheEntryOptions StatsEntryOptions = new()
    {
        Expiration = StatsExpiration,
        LocalCacheExpiration = StatsExpiration
    };

    /// <summary><c>admin:stats:{days}</c> — the dashboard for a window of <paramref name="days"/> days.</summary>
    public static string Stats(int days) => $"admin:stats:{days}";
}
