using System.Collections.Concurrent;
using System.Text.Json;
using CodeBench.Contracts;
using NATS.Client.ObjectStore;

namespace CodeBench.Worker.Messaging;

/// <summary>
/// Problem bundles from the object store <c>problem-bundles</c> (2.9.3, guide 09): a key <c>{slug}/v{version}</c> is never
/// overwritten (MQ-06), so a bundle read once is cached for the life of the process — no expiry, no staleness. A failed
/// load (not back-filled yet, NATS blip) isn't cached; the next job for that key tries again. Concurrent jobs for the same
/// key share one load. Bounded: past <see cref="MaxEntries"/> the cache starts over.
/// </summary>
internal sealed class BundleCache(INatsObjContext objectStore)
{
    internal const int MaxEntries = 256;

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<string, Lazy<Task<ProblemBundle>>> _bundles = new(StringComparer.Ordinal);

    internal int Count => _bundles.Count;

    public async Task<ProblemBundle> GetAsync(string slug, int version, CancellationToken cancellationToken)
    {
        string key = Buckets.ProblemBundleKey(slug, version);
        if (_bundles.Count >= MaxEntries && !_bundles.ContainsKey(key))
        {
            _bundles.Clear();
        }

        Lazy<Task<ProblemBundle>> entry = _bundles.GetOrAdd(key, k => new Lazy<Task<ProblemBundle>>(() => LoadAsync(k)));
        try
        {
            return await entry.Value.WaitAsync(cancellationToken);
        }
        catch (Exception) when (entry.Value.IsFaulted || entry.Value.IsCanceled)
        {
            _bundles.TryRemove(new KeyValuePair<string, Lazy<Task<ProblemBundle>>>(key, entry));   // retry on the next job
            throw;
        }
    }

    /// <summary>Not tied to one job's token: a shared load must not fail for everyone because one caller gave up.</summary>
    private async Task<ProblemBundle> LoadAsync(string key)
    {
        INatsObjStore store = await objectStore.GetObjectStoreAsync(Buckets.ProblemBundles);
        byte[] bytes = await store.GetBytesAsync(key);
        return JsonSerializer.Deserialize<ProblemBundle>(bytes, WireJson)
               ?? throw new InvalidDataException($"Problem bundle {key} is empty.");
    }
}
