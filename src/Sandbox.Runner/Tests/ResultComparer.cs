using System.Text.Json;

namespace CodeBench.Sandbox.Runner.Tests;

/// <summary>
/// Compares the returned value (serialised to JSON) with the expected JSON (2.7.4, guide 09):
/// <list type="table">
/// <item><term><c>exact</c></term><description>JSON-equal (<see cref="JsonElement.DeepEquals"/>)</description></item>
/// <item><term><c>unordered</c></term><description>top-level arrays with the same elements in any order</description></item>
/// <item><term><c>unorderedNested</c></term><description>unordered outer array of ordered inner arrays (e.g. intervals)</description></item>
/// <item><term><c>approx</c></term><description>same shape; numbers within 1e-6 (absolute, or relative for large values)</description></item>
/// </list>
/// Unordered modes match elements by their canonical JSON as a multiset, so 50 000 intervals compare in O(n).
/// </summary>
internal static class ResultComparer
{
    internal const double Tolerance = 1e-6;

    public static bool TryParseMode(string? mode, out CompareMode compareMode)
    {
        compareMode = mode switch
        {
            null or "" or "exact" => CompareMode.Exact,
            "unordered" => CompareMode.Unordered,
            "unorderedNested" => CompareMode.UnorderedNested,
            "approx" => CompareMode.Approx,
            _ => (CompareMode)(-1)
        };
        return Enum.IsDefined(compareMode);
    }

    public static bool AreEqual(JsonElement expected, JsonElement actual, CompareMode mode) => mode switch
    {
        CompareMode.Exact => JsonElement.DeepEquals(expected, actual),
        CompareMode.Unordered => SameMultiset(expected, actual, requireArrayElements: false),
        CompareMode.UnorderedNested => SameMultiset(expected, actual, requireArrayElements: true),
        CompareMode.Approx => Approximately(expected, actual),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown compare mode.")
    };

    private static bool SameMultiset(JsonElement expected, JsonElement actual, bool requireArrayElements)
    {
        if (expected.ValueKind != JsonValueKind.Array || actual.ValueKind != JsonValueKind.Array
            || expected.GetArrayLength() != actual.GetArrayLength())
        {
            return false;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (JsonElement item in expected.EnumerateArray())
        {
            string key = Canonical(item);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        foreach (JsonElement item in actual.EnumerateArray())
        {
            if (requireArrayElements && item.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            string key = Canonical(item);
            if (!counts.TryGetValue(key, out int remaining) || remaining == 0)
            {
                return false;
            }

            counts[key] = remaining - 1;
        }

        return true;
    }

    private static bool Approximately(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind == JsonValueKind.Number && actual.ValueKind == JsonValueKind.Number)
        {
            double e = expected.GetDouble(), a = actual.GetDouble();
            double difference = Math.Abs(e - a);
            return difference <= Tolerance || difference <= Tolerance * Math.Max(Math.Abs(e), Math.Abs(a));
        }

        if (expected.ValueKind != actual.ValueKind)
        {
            return false;
        }

        return expected.ValueKind switch
        {
            JsonValueKind.Array => expected.GetArrayLength() == actual.GetArrayLength()
                                   && expected.EnumerateArray().Zip(actual.EnumerateArray()).All(p => Approximately(p.First, p.Second)),
            JsonValueKind.Object => SameKeys(expected, actual)
                                    && expected.EnumerateObject().All(p => Approximately(p.Value, actual.GetProperty(p.Name))),
            _ => JsonElement.DeepEquals(expected, actual)
        };
    }

    private static bool SameKeys(JsonElement expected, JsonElement actual) =>
        expected.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
            .SequenceEqual(actual.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>Compact JSON with no insignificant whitespace — equal values produce equal strings.</summary>
    private static string Canonical(JsonElement element) => JsonSerializer.Serialize(element);
}
