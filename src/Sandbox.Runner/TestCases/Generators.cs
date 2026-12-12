using System.Text.Json;
using System.Text.Json.Nodes;

namespace CodeBench.Sandbox.Runner.TestCases;

/// <summary>
/// Seeded input generators for large tests (2.7.5, guide 09): an argument <c>{"$gen": name, …, "seed": n}</c> becomes
/// data, identical for the learner's code and the reference solution, and across runs.
/// <list type="bullet">
/// <item><c>randomInts</c> — <c>count</c>, <c>min</c>, <c>max</c> → <c>int[]</c></item>
/// <item><c>sortedInts</c> — same parameters, sorted ascending</item>
/// <item><c>randomStrings</c> — <c>length</c>, <c>alphabet</c>; with <c>count</c> a <c>string[]</c>, else one <c>string</c></item>
/// <item><c>randomIntervals</c> — <c>count</c>, <c>maxStart</c>, <c>maxLength</c> → <c>int[][]</c> of <c>[start, end]</c></item>
/// </list>
/// </summary>
internal static class Generators
{
    internal const string Key = "$gen";
    internal const int MaxElements = 5_000_000;

    public static bool IsGenerator(JsonElement argument) =>
        argument.ValueKind == JsonValueKind.Object && argument.TryGetProperty(Key, out _);

    /// <summary>The generated value as JSON, ready to bind to the parameter type like a literal argument.</summary>
    public static JsonElement Generate(JsonElement spec)
    {
        string name = spec.GetProperty(Key).GetString() ?? throw Invalid("$gen must be a string");
        var random = new DeterministicRandom(Long(spec, "seed", 0));

        JsonNode value = name switch
        {
            "randomInts" => Ints(spec, random, sorted: false),
            "sortedInts" => Ints(spec, random, sorted: true),
            "randomStrings" => Strings(spec, random),
            "randomIntervals" => Intervals(spec, random),
            _ => throw Invalid($"unknown generator '{name}'")
        };

        return JsonSerializer.SerializeToElement(value);
    }

    private static JsonArray Ints(JsonElement spec, DeterministicRandom random, bool sorted)
    {
        int count = Count(spec, "count");
        int min = Int(spec, "min", 0);
        int max = Int(spec, "max", 1_000_000);

        int[] values = new int[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = random.NextInt(min, max);
        }

        if (sorted)
        {
            Array.Sort(values);
        }

        return [.. values.Select(v => (JsonNode)v)];
    }

    private static JsonNode Strings(JsonElement spec, DeterministicRandom random)
    {
        int length = Count(spec, "length");
        string alphabet = spec.TryGetProperty("alphabet", out JsonElement a) && a.GetString() is { Length: > 0 } given
            ? given
            : "abcdefghijklmnopqrstuvwxyz";

        if (!spec.TryGetProperty("count", out _))
        {
            return JsonValue.Create(NextString(random, length, alphabet));
        }

        int count = Count(spec, "count");
        if ((long)count * length > MaxElements)
        {
            throw Invalid($"randomStrings would generate more than {MaxElements} characters");
        }

        return new JsonArray([.. Enumerable.Range(0, count).Select(_ => (JsonNode)NextString(random, length, alphabet))]);
    }

    private static JsonArray Intervals(JsonElement spec, DeterministicRandom random)
    {
        int count = Count(spec, "count");
        int maxStart = Int(spec, "maxStart", 1_000_000);
        int maxLength = Int(spec, "maxLength", 100);

        var intervals = new JsonArray();
        for (int i = 0; i < count; i++)
        {
            int start = random.NextInt(0, maxStart);
            int end = start + random.NextInt(0, maxLength);
            intervals.Add(new JsonArray(start, end));
        }

        return intervals;
    }

    private static string NextString(DeterministicRandom random, int length, string alphabet) =>
        string.Create(length, (random, alphabet), static (span, state) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = state.alphabet[state.random.NextInt(0, state.alphabet.Length - 1)];
            }
        });

    private static int Count(JsonElement spec, string name)
    {
        int count = Int(spec, name, -1);
        if (count is < 0 or > MaxElements)
        {
            throw Invalid($"'{name}' must be between 0 and {MaxElements}");
        }

        return count;
    }

    private static int Int(JsonElement spec, string name, int fallback) =>
        spec.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : fallback;

    private static long Long(JsonElement spec, string name, long fallback) =>
        spec.TryGetProperty(name, out JsonElement value) ? value.GetInt64() : fallback;

    private static InvalidDataException Invalid(string reason) => new($"Generator spec invalid: {reason}");
}
