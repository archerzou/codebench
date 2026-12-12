using System.Text.Json;

namespace CodeBench.Sandbox.Runner.TestCases;

/// <summary>
/// Turns a test's <c>args</c> (a JSON array, one element per parameter; elements may be <c>$gen</c> specs) into CLR
/// arguments with <c>System.Text.Json</c> (2.7.4). <see cref="Resolve"/> expands generators once per test — the reference
/// solution and the submission get the same data; <see cref="Bind"/> then builds a <b>fresh</b> argument set per
/// invocation, so a method that mutates its input (sorting in place) can't affect the next measured run.
/// </summary>
internal sealed class ArgumentBinder
{
    private static readonly JsonSerializerOptions Json = new();

    private readonly IReadOnlyList<JsonElement> _arguments;
    private readonly IReadOnlyList<Type> _parameterTypes;

    public ArgumentBinder(IReadOnlyList<JsonElement> resolvedArguments, IReadOnlyList<Type> parameterTypes)
    {
        ArgumentNullException.ThrowIfNull(resolvedArguments);
        ArgumentNullException.ThrowIfNull(parameterTypes);

        if (resolvedArguments.Count != parameterTypes.Count)
        {
            throw new InvalidDataException(
                $"The test has {resolvedArguments.Count} argument(s) but the method takes {parameterTypes.Count}.");
        }

        _arguments = resolvedArguments;
        _parameterTypes = parameterTypes;
    }

    /// <summary>The test's arguments as JSON with every <c>$gen</c> expanded.</summary>
    public static IReadOnlyList<JsonElement> Resolve(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("A test's args must be a JSON array.");
        }

        return [.. args.EnumerateArray().Select(a => Generators.IsGenerator(a) ? Generators.Generate(a) : a.Clone())];
    }

    public object?[] Bind()
    {
        object?[] bound = new object?[_arguments.Count];
        for (int i = 0; i < bound.Length; i++)
        {
            bound[i] = _arguments[i].Deserialize(_parameterTypes[i], Json);
        }

        return bound;
    }
}
