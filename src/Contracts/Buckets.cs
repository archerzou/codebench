namespace CodeBench.Contracts;

/// <summary>NATS object store buckets (NM-09: kebab-case).</summary>
public static class Buckets
{
    /// <summary>
    /// Versioned problem bundles (signature, all tests incl. hidden, limits, …) written by the API on publish and read by
    /// the worker (guide 09, ADR 0005). Keys are <see cref="ProblemBundleKey"/>; a key is never overwritten (MQ-06).
    /// </summary>
    public const string ProblemBundles = "problem-bundles";

    /// <summary><c>{slug}/v{version}</c>, e.g. <c>sum-of-evens/v3</c>.</summary>
    public static string ProblemBundleKey(string slug, int version) => $"{slug}/v{version}";

    /// <summary>
    /// <c>{slug}/validate-{fingerprint}</c>: a draft's bundle for an admin validation run (3A.4). Content-addressed (the
    /// fingerprint is a hash of the draft's content, tests and the code under test), so it is immutable like a version key.
    /// </summary>
    public static string ValidationBundleKey(string slug, string fingerprint) => $"{slug}/validate-{fingerprint}";

    /// <summary>A key the worker may load for <paramref name="slug"/>: one of that problem's own bundles, nothing else.</summary>
    public static bool IsBundleKeyOf(string slug, string? key) =>
        !string.IsNullOrEmpty(slug)
        && key is not null
        && key.StartsWith(slug + "/", StringComparison.Ordinal)
        && key.Length > slug.Length + 1
        && !key.Contains("..", StringComparison.Ordinal)
        && key.IndexOf('/', slug.Length + 1) < 0;
}
