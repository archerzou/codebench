using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeBench.Contracts;
using CodeBench.Sandbox.Runner.Compilation;
using CodeBench.Sandbox.Runner.Harness;
using CodeBench.Sandbox.Runner.Tests;

namespace CodeBench.Sandbox.Runner.Graders.Algorithms;

/// <summary>
/// Grades one algorithms submission (2.7, guide 03 + 09):
/// <list type="number">
/// <item><c>$ref: reference</c> expectations are computed first — the reference solution is compiled into its own
/// collectible context, run once per such test, and that context is unloaded before the submission is compiled.</item>
/// <item>The submission is compiled (<c>CompileError</c> with line/column on failure) and loaded collectibly.</item>
/// <item>Selected tests run in bundle order, visible ones first (a Run selects only visible tests): bind → measure →
/// compare → budgets.</item>
/// </list>
/// Verdict: any wrong answer or unexpected exception → <c>WrongAnswer</c>; else any budget over → <c>BudgetExceeded</c>;
/// else <c>Accepted</c>. A broken bundle (bad args, unknown generator, failing reference) throws
/// <see cref="InvalidDataException"/>, which the host turns into <c>InternalError</c> — never the learner's fault.
/// </summary>
internal static class AlgorithmsGrader
{
    internal const int MaxMessageLength = 500;
    internal const int MaxDetailJsonLength = 1_000;

    private static readonly JsonSerializerOptions ResultJson = new();

    private enum TestKind
    {
        Passed,
        Wrong,
        OverBudget
    }

    public static SandboxRunResult Grade(SandboxRunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ProblemBundle bundle = request.Bundle;

        if (request.Code.Length > RunnerProtocol.MaxCodeLength)
        {
            return CompileError($"Your code is longer than {RunnerProtocol.MaxCodeLength / 1024} KB.");
        }

        BundleTest[] selected = [.. bundle.Tests.Where(t => !t.IsHidden), .. bundle.Tests.Where(t => request.IncludeHidden && t.IsHidden)];
        Dictionary<string, IReadOnlyList<JsonElement>> arguments = selected.ToDictionary(
            t => t.Name, t => ArgumentBinder.Resolve(t.Args), StringComparer.Ordinal);

        Dictionary<string, JsonElement> referenceExpectations = ReferenceExpectations(bundle, selected, arguments);

        CompileOutcome compiled = SubmissionCompiler.Compile(request.Code, "Submission");
        if (!compiled.Succeeded)
        {
            return CompileError(compiled.Errors);
        }

        var context = new SubmissionLoadContext("submission");
        try
        {
            Assembly assembly = context.LoadImage(compiled.Image!);
            var method = SolutionMethod.Find(assembly, bundle.Signature, out string? error);
            if (method is null)
            {
                return CompileError(error);
            }

            List<(TestOutcome Test, TestKind Kind)> results = [.. selected.Select(test =>
                Run(test, method, new ArgumentBinder(arguments[test.Name], method.ParameterTypes), referenceExpectations))];

            return new SandboxRunResult(Verdict(results.Select(r => r.Kind)), null, [.. results.Select(r => r.Test)]);
        }
        finally
        {
            context.Unload();
        }
    }

    private static (TestOutcome, TestKind) Run(
        BundleTest test, SolutionMethod method, ArgumentBinder binder, Dictionary<string, JsonElement> referenceExpectations)
    {
        if (!ResultComparer.TryParseMode(test.Compare, out CompareMode mode))
        {
            throw new InvalidDataException($"Test '{test.Name}' has unknown compare mode '{test.Compare}'.");
        }

        var measured = Measurement.Of(method, binder);

        if (measured.Exception is { } thrown)
        {
            bool expected = test.ExpectedException is { } name && (thrown.GetType().Name == name || thrown.GetType().FullName == name);
            return expected
                ? (ToOutcome(test, true, measured, null, null), TestKind.Passed)
                : (ToOutcome(test, false, measured, $"{thrown.GetType().Name}: {Truncate(thrown.Message)}", null), TestKind.Wrong);
        }

        if (test.ExpectedException is { } missing)
        {
            return (ToOutcome(test, false, measured, $"Expected {missing} to be thrown, but the method returned.", null), TestKind.Wrong);
        }

        JsonElement expectedValue = referenceExpectations.TryGetValue(test.Name, out JsonElement computed)
            ? computed
            : test.Expected ?? throw new InvalidDataException($"Test '{test.Name}' has no expected value.");
        JsonElement actual = Serialize(measured.ReturnValue, method);

        if (!ResultComparer.AreEqual(expectedValue, actual, mode))
        {
            string message = $"Expected {Preview(expectedValue)} but got {Preview(actual)}.";
            return (ToOutcome(test, false, measured, message, (expectedValue, actual)), TestKind.Wrong);
        }

        List<string> over = [];
        if (test.TimeBudgetMs is { } timeMs && measured.ElapsedMicros > timeMs * 1_000L)
        {
            over.Add(string.Create(CultureInfo.InvariantCulture, $"time {measured.ElapsedMicros / 1_000.0:0.###} ms > {timeMs} ms"));
        }

        if (test.AllocBudgetBytes is { } bytes && measured.AllocatedBytes > bytes)
        {
            over.Add(string.Create(CultureInfo.InvariantCulture, $"allocations {measured.AllocatedBytes} B > {bytes} B"));
        }

        return over.Count == 0
            ? (ToOutcome(test, true, measured, null, null), TestKind.Passed)
            : (ToOutcome(test, false, measured, "Correct, but over budget: " + string.Join("; ", over) + ".", null), TestKind.OverBudget);
    }

    /// <summary>
    /// Runs the reference solution for every selected test that expects <c>$ref: reference</c>, then unloads it — before
    /// the submission is compiled, so the two never share a load context.
    /// </summary>
    private static Dictionary<string, JsonElement> ReferenceExpectations(
        ProblemBundle bundle, BundleTest[] selected, Dictionary<string, IReadOnlyList<JsonElement>> arguments)
    {
        BundleTest[] needed = [.. selected.Where(t => IsReference(t.Expected))];
        var expectations = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (needed.Length == 0)
        {
            return expectations;
        }

        string reference = bundle.ReferenceSolution
                           ?? throw new InvalidDataException("A test expects $ref: reference but the bundle has no reference solution.");
        CompileOutcome compiled = SubmissionCompiler.Compile(reference, "Reference");
        if (!compiled.Succeeded)
        {
            throw new InvalidDataException("The reference solution does not compile: " + compiled.Errors);
        }

        var context = new SubmissionLoadContext("reference");
        try
        {
            SolutionMethod method = SolutionMethod.Find(context.LoadImage(compiled.Image!), bundle.Signature, out string? error)
                                    ?? throw new InvalidDataException("Reference solution: " + error);
            foreach (BundleTest test in needed)
            {
                object? value = Measurement.Once(method, new ArgumentBinder(arguments[test.Name], method.ParameterTypes));
                expectations[test.Name] = Serialize(value, method);
            }
        }
        catch (Exception exception) when (exception is not InvalidDataException and not OutOfMemoryException)
        {
            throw new InvalidDataException("The reference solution failed: " + exception.Message, exception);
        }
        finally
        {
            context.Unload();
        }

#pragma warning disable S1215 // Deliberate: make the unloaded reference context collectable before user code is compiled.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
#pragma warning restore S1215
        return expectations;
    }

    /// <summary>A wrong answer outranks a blown budget; nothing wrong and nothing over is Accepted.</summary>
    private static string Verdict(IEnumerable<TestKind> kinds)
    {
        TestKind[] all = [.. kinds];
        if (all.Contains(TestKind.Wrong))
        {
            return Verdicts.WrongAnswer;
        }

        return all.Contains(TestKind.OverBudget) ? Verdicts.BudgetExceeded : Verdicts.Accepted;
    }

    internal static bool IsReference(JsonElement? expected) =>
        expected is { ValueKind: JsonValueKind.Object } value
        && value.TryGetProperty("$ref", out JsonElement target)
        && target.ValueKind == JsonValueKind.String
        && target.GetString() == "reference";

    private static TestOutcome ToOutcome(
        BundleTest test, bool passed, Measurement measured, string? message, (JsonElement Expected, JsonElement Actual)? values)
    {
        var details = new JsonObject
        {
            ["timeBudgetMs"] = test.TimeBudgetMs,
            ["allocBudgetBytes"] = test.AllocBudgetBytes
        };
        if (values is { } shown && Fits(shown.Expected) && Fits(shown.Actual))
        {
            details["expected"] = JsonNode.Parse(shown.Expected.GetRawText());
            details["actual"] = JsonNode.Parse(shown.Actual.GetRawText());
        }

        return new TestOutcome(test.Name, passed, measured.ElapsedMicros, measured.AllocatedBytes, message,
            JsonSerializer.SerializeToElement(details));
    }

    /// <summary>By the value's runtime type: a materialised lazy result is a list, not the declared iterator type.</summary>
    private static JsonElement Serialize(object? value, SolutionMethod method) =>
        JsonSerializer.SerializeToElement(value, value?.GetType() ?? method.Method.ReturnType, ResultJson);

    private static SandboxRunResult CompileError(string? errors) => new(Verdicts.CompileError, errors, []);

    private static bool Fits(JsonElement value) => value.GetRawText().Length <= MaxDetailJsonLength;

    private static string Preview(JsonElement value) => Text.Shorten(value.GetRawText(), 120);

    private static string Truncate(string text) => Text.Shorten(text, MaxMessageLength);
}
