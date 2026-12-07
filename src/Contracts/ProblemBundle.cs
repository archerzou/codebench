using System.Text.Json;

namespace CodeBench.Contracts;

/// <summary>
/// Everything a grader needs for one published problem version, stored in the object store
/// <see cref="Buckets.ProblemBundles"/> under <see cref="Buckets.ProblemBundleKey"/> (guide 09, ADR 0005). Immutable
/// once written (MQ-06): a new version is a new key. Contains hidden tests, so it travels only API → NATS → worker →
/// sandbox stdin, never to a browser. Never contains the reference solution. Evolves additively (MQ-05).
/// </summary>
public sealed record ProblemBundle(
    string Slug,
    int Version,
    string GraderKind,
    string Signature,
    BundleLimits Limits,
    IReadOnlyList<BundleTest> Tests,
    string? Schema,
    string? SeedSql,
    string? Model,
    JsonElement? PlanRules,
    JsonElement? Metrics);
