using System.Text.Json;
using CodeBench.Sandbox.Runner.Compilation;
using CodeBench.Sandbox.Runner.Graders.Algorithms;
using CodeBench.Sandbox.Runner.TestCases;

namespace Sandbox.Runner.UnitTests.Graders.Algorithms;

/// <summary>2.7.6: allocations counted on this thread (arguments excluded), exceptions captured, fresh input per run.</summary>
public sealed class MeasurementTests
{
    private static SolutionMethod Method(string body)
    {
        CompileOutcome outcome = SubmissionCompiler.Compile("public class Solution { " + body + " }", "Test");
        outcome.Succeeded.ShouldBeTrue(outcome.Errors);
        return SolutionMethod.Find(new SubmissionLoadContext("test").LoadImage(outcome.Image!), "public int F(int[] xs)", out _)!;
    }

    private static Measurement Measure(string body, string args = "[[1,2,3]]")
    {
        SolutionMethod method = Method(body);
        return Measurement.Of(method, new ArgumentBinder(ArgumentBinder.Resolve(JsonElement.Parse(args)), method.ParameterTypes));
    }

    [Fact]
    public void Of_Should_CountOnlyTheMethodsAllocations_When_Measuring()
    {
        // Stored in a field so it escapes: .NET 10 can stack-allocate a non-escaping array, which isn't a heap allocation.
        Measurement allocating = Measure("static byte[] _kept = []; public int F(int[] xs) { _kept = new byte[10_000]; return _kept.Length; }");
        Measurement free = Measure("public int F(int[] xs) => xs.Length;", args: "[[" + string.Join(",", Enumerable.Range(0, 10_000)) + "]]");

        allocating.AllocatedBytes.ShouldBeInRange(10_000, 10_200);
        free.AllocatedBytes.ShouldBeLessThan(100);   // binding the 10k-element input happens outside the window
        allocating.ReturnValue.ShouldBe(10_000);
    }

    [Fact]
    public void Of_Should_CaptureTheException_When_TheMethodThrows()
    {
        Measurement measured = Measure("public int F(int[] xs) => throw new ArgumentException(\"bad input\");");

        measured.Exception.ShouldBeOfType<ArgumentException>().Message.ShouldBe("bad input");
    }

    [Fact]
    public void Of_Should_GiveEveryRunAFreshInput_When_TheMethodMutatesIt()
    {
        // Would throw on the second run if it received the array it zeroed on the first.
        Measurement measured = Measure("public int F(int[] xs) { if (xs[0] == 0) throw new InvalidOperationException(\"reused\"); xs[0] = 0; return 1; }");

        measured.Exception.ShouldBeNull();
        measured.ReturnValue.ShouldBe(1);
    }

    [Fact]
    public void Of_Should_TimeTheDeferredWork_When_TheMethodReturnsAnIterator()
    {
        // A yield iterator: without materialising inside the window, only its creation (nanoseconds) would be timed.
        Measurement measured = Measure("public IEnumerable<int> F(int[] xs) { foreach (var x in xs) { System.Threading.Thread.Sleep(20); yield return x; } }");

        measured.Exception.ShouldBeNull();
        measured.ElapsedMicros.ShouldBeGreaterThanOrEqualTo(55_000);   // 3 elements × 20 ms
        measured.ReturnValue.ShouldBeOfType<List<object?>>().ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void Of_Should_BlameTheLearner_When_TheIteratorThrowsWhileEnumerated()
    {
        Measurement measured = Measure("public IEnumerable<int> F(int[] xs) { yield return 1; throw new InvalidOperationException(\"late\"); }");

        measured.Exception.ShouldBeOfType<InvalidOperationException>().Message.ShouldBe("late");
    }

    [Fact]
    public void Materialize_Should_KeepNormalAnswersAsTheyAre_When_NothingIsLazy()
    {
        int[][] answer = [[1, 2], [3, 4]];

        Measurement.Materialize(answer, 0).ShouldBeSameAs(answer);   // no copy, no extra allocation
        Measurement.Materialize("text", 0).ShouldBe("text");
    }
}
