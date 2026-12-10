using System.Text.Json;

namespace CodeBench.Contracts;

/// <summary>
/// Everything a grader needs for one published problem version, stored in the object store
/// <see cref="Buckets.ProblemBundles"/> under <see cref="Buckets.ProblemBundleKey"/> (guide 09, ADR 0005). Immutable
/// once written (MQ-06): a new version is a new key. Contains hidden tests, so it travels only API → NATS → worker →
/// sandbox stdin, never to a browser (CLAUDE.md invariant). Evolves additively (MQ-05).
/// <para>
/// <see cref="ReferenceSolution"/> is set only when a test's expected value is <c>{"$ref": "reference"}</c>: the runner
/// then compiles and runs it first, in its own collectible load context, unloaded before the user's code is compiled.
/// </para>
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
    JsonElement? Metrics,
    string? ReferenceSolution = null);
