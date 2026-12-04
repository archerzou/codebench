using Microsoft.Extensions.Caching.Hybrid;

namespace Web.Api.Common.Caching;

internal static class HybridCacheExtensions
{
    // Cache lookup only: on a miss HybridCache returns default without calling a factory.
    private static readonly HybridCacheEntryOptions LookupOnly = new() { Flags = HybridCacheEntryFlags.DisableUnderlyingData };

    /// <summary>
    /// <c>GetOrCreateAsync</c> for lookups where <c>null</c> means "doesn't exist (yet)": a found value is cached, a
    /// <c>null</c> never is, and a <c>null</c> already in the cache is ignored.
    /// <para>
    /// Replaces "GetOrCreate, then RemoveAsync on null". That pattern races with Redis: HybridCache's L2 write of the
    /// <c>null</c> can land after the remove, so a just-created user / just-published problem stayed "not found" until
    /// the entry expired (flaky <c>GetMe_Should_FindUser_When_ProvisionedAfterFirstRequest</c>). Here a miss is
    /// never written by us, and any stale <c>null</c> is never trusted, so the race can't produce a wrong answer.
    /// </para>
    /// </summary>
    public static async ValueTask<T> GetOrCreateUnlessNullAsync<TState, T>(
        this HybridCache cache,
        string key,
        TState state,
        Func<TState, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions options,
        IEnumerable<string>? tags,
        CancellationToken cancellationToken)
    {
        T cached = await cache.GetOrCreateAsync(key, static _ => ValueTask.FromResult(default(T)!), LookupOnly, cancellationToken: cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        T value = await factory(state, cancellationToken);
        if (value is not null)
        {
            await cache.SetAsync(key, value, options, tags, cancellationToken);
        }

        return value;
    }
}
