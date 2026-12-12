using Microsoft.Extensions.Caching.Hybrid;
using Web.Api.Common.Caching;
using Web.Api.UnitTests.Abstractions;

namespace Web.Api.UnitTests.Common.Caching;

/// <summary>Never cache "doesn't exist (yet)": user ids, problems and permissions are looked up this way.</summary>
public sealed class HybridCacheExtensionsTests : BaseHandlerTest
{
    private static readonly HybridCacheEntryOptions Options = new() { Expiration = TimeSpan.FromMinutes(5) };

    [Fact]
    public async Task GetOrCreateUnlessNullAsync_Should_CacheAFoundValue_When_ItExists()
    {
        HybridCache cache = CreateCache();
        int calls = 0;
        ValueTask<string?> Load(int _, CancellationToken __)
        { calls++; return ValueTask.FromResult<string?>("found"); }

        (await cache.GetOrCreateUnlessNullAsync("k", 0, Load, Options, tags: null, CancellationToken.None)).ShouldBe("found");
        (await cache.GetOrCreateUnlessNullAsync("k", 0, Load, Options, tags: null, CancellationToken.None)).ShouldBe("found");

        calls.ShouldBe(1);
    }

    [Fact]
    public async Task GetOrCreateUnlessNullAsync_Should_FindTheValue_When_ItAppearsAfterAMiss()
    {
        HybridCache cache = CreateCache();
        Guid? stored = null;   // the "database": empty at first, provisioned a moment later
        ValueTask<Guid?> Load(int _, CancellationToken __) => ValueTask.FromResult(stored);

        (await cache.GetOrCreateUnlessNullAsync("users:ext:x", 0, Load, Options, tags: null, CancellationToken.None)).ShouldBeNull();

        stored = Guid.NewGuid();

        (await cache.GetOrCreateUnlessNullAsync("users:ext:x", 0, Load, Options, tags: null, CancellationToken.None)).ShouldBe(stored);
    }

    [Fact]
    public async Task GetOrCreateUnlessNullAsync_Should_IgnoreAStaleNull_When_OneIsAlreadyCached()
    {
        // The CI race, made deterministic: a null for the key already sits in the cache (HybridCache's L2 write of
        // an earlier miss landed after the old RemoveAsync). It must not hide a record that now exists.
        HybridCache cache = CreateCache();
        await cache.SetAsync<Guid?>("users:ext:x", null, Options);
        var id = Guid.NewGuid();

        Guid? result = await cache.GetOrCreateUnlessNullAsync("users:ext:x", 0,
            (_, _) => ValueTask.FromResult<Guid?>(id), Options, tags: null, CancellationToken.None);

        result.ShouldBe(id);
    }

    [Fact]
    public async Task GetOrCreateUnlessNullAsync_Should_TagTheCachedValue_When_TagsAreGiven()
    {
        HybridCache cache = CreateCache();
        int calls = 0;
        ValueTask<string?> Load(int _, CancellationToken __)
        { calls++; return ValueTask.FromResult<string?>($"v{calls}"); }

        (await cache.GetOrCreateUnlessNullAsync("problems:x", 0, Load, Options, ["problems"], CancellationToken.None)).ShouldBe("v1");
        await cache.RemoveByTagAsync("problems");

        (await cache.GetOrCreateUnlessNullAsync("problems:x", 0, Load, Options, ["problems"], CancellationToken.None)).ShouldBe("v2");
    }
}
