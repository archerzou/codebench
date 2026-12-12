using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CodeBench.Sandbox.Runner.TestCases;

/// <summary>
/// Compares the returned value (serialised to JSON) with the expected JSON (2.7.4, guide 09):
/// <list type="table">
/// <item><term><c>exact</c></term><description>JSON-equal (<see cref="JsonElement.DeepEquals"/>)</description></item>
/// <item><term><c>unordered</c></term><description>top-level arrays with the same elements in any order</description></item>
/// <item><term><c>unorderedNested</c></term><description>unordered outer array of ordered inner arrays (e.g. intervals)</description></item>
/// <item><term><c>approx</c></term><description>same shape; numbers within 1e-6 (absolute, or relative for large values)</description></item>
/// </list>
/// Unordered modes match elements by a value-canonical key (<see cref="Canonical"/>) as a multiset, so 50 000 intervals
/// compare in O(n) and <c>1.0</c> matches <c>1</c> as it does in <c>exact</c>.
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

    /// <summary>
    /// A value-canonical key: equal JSON values give equal strings — numbers by value (<c>1.0</c> ≡ <c>1</c> ≡ <c>1e0</c>),
    /// object properties sorted, array order kept. Raw serialisation would keep the authored spelling, so
    /// <c>[[1.0,2.0]]</c> and an <c>int[][]</c> result <c>[[1,2]]</c> wouldn't match although <c>exact</c> says they do.
    /// </summary>
    internal static string Canonical(JsonElement element)
    {
        var key = new StringBuilder();
        Append(key, element);
        return key.ToString();
    }

    private static void Append(StringBuilder key, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                key.Append(Number(element.GetRawText()));
                break;
            case JsonValueKind.String:
                key.Append(JsonSerializer.Serialize(element.GetString()));
                break;
            case JsonValueKind.Array:
                key.Append('[');
                bool firstItem = true;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    key.Append(firstItem ? "" : ",");
                    firstItem = false;
                    Append(key, item);
                }

                key.Append(']');
                break;
            case JsonValueKind.Object:
                key.Append('{');
                bool firstProperty = true;
                foreach (JsonProperty property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    key.Append(firstProperty ? "" : ",").Append(JsonSerializer.Serialize(property.Name)).Append(':');
                    firstProperty = false;
                    Append(key, property.Value);
                }

                key.Append('}');
                break;
            default:
                key.Append(element.GetRawText());   // true, false, null
                break;
        }
    }

    /// <summary>Exact decimal when it fits (trailing zeros dropped), else the shortest round-trip double.</summary>
    private static string Number(string raw)
    {
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal exact))
        {
            return (exact / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
        }

        return double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture);
    }
}
