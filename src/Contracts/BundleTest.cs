using System.Text.Json;

namespace CodeBench.Contracts;

/// <summary>
/// One data-driven test in a <see cref="ProblemBundle"/>, in problem order. <c>Args</c> may contain <c>$gen</c>
/// generators; <c>Compare</c> is <c>exact</c> · <c>unordered</c> · <c>unorderedNested</c> · <c>approx</c>.
/// A Run grades only tests with <c>IsHidden = false</c> (<see cref="GradeRequested.IncludeHidden"/>).
/// </summary>
public sealed record BundleTest(
    string Name,
    bool IsHidden,
    JsonElement Args,
    JsonElement? Expected,
    string? ExpectedException,
    string Compare,
    int? TimeBudgetMs,
    long? AllocBudgetBytes);
