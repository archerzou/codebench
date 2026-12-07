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
}
