using CodeBench.Contracts;
using CodeBench.Sandbox.Runner.Graders.Algorithms;

namespace Sandbox.Runner.UnitTests.Graders.Algorithms;

/// <summary>
/// 2.7 end to end on the real seed problems: the reference solution is Accepted on every test (hidden included),
/// learners' typical mistakes get the right verdict and message, and a Run sees visible tests only.
/// </summary>
public sealed class AlgorithmsGraderTests
{
    private static SandboxRunResult Grade(string slug, string code, bool includeHidden = true) =>
        AlgorithmsGrader.Grade(new SandboxRunRequest(RepositoryBundles.For(slug), code, includeHidden));

    public static TheoryData<string> Slugs => [.. RepositoryBundles.AlgorithmSlugs];

    [Theory]
    [MemberData(nameof(Slugs))]
    public void Grade_Should_AcceptTheReferenceSolution_When_SubmittedOnEveryTest(string slug)
    {
        ProblemBundle bundle = RepositoryBundles.For(slug);

        SandboxRunResult result = Grade(slug, RepositoryBundles.ReferenceOf(slug));

        result.Verdict.ShouldBe(Verdicts.Accepted, string.Join("; ", result.Tests.Where(t => !t.Passed).Select(t => $"{t.Name}: {t.Message}")));
        result.Tests.Count.ShouldBe(bundle.Tests.Count);
        result.Tests.ShouldAllBe(t => t.Passed);
        // visible tests first, then hidden, each group in bundle order
        result.Tests.Select(t => t.Name).ShouldBe([.. bundle.Tests.Where(t => !t.IsHidden).Concat(bundle.Tests.Where(t => t.IsHidden)).Select(t => t.Name)]);
    }

    [Theory]
    [MemberData(nameof(Slugs))]
    public void Grade_Should_RunOnlyVisibleTests_When_ItIsARun(string slug)
    {
        ProblemBundle bundle = RepositoryBundles.For(slug);

        SandboxRunResult result = Grade(slug, RepositoryBundles.ReferenceOf(slug), includeHidden: false);

        result.Tests.Select(t => t.Name).ShouldBe([.. bundle.Tests.Where(t => !t.IsHidden).Select(t => t.Name)]);
    }

    [Theory]
    [MemberData(nameof(Slugs))]
    public void Grade_Should_ReportWrongAnswerWithTheException_When_StarterCodeIsSubmitted(string slug)
    {
        SandboxRunResult result = Grade(slug, RepositoryBundles.StarterOf(slug));

        result.Verdict.ShouldBe(Verdicts.WrongAnswer);
        result.Tests.ShouldAllBe(t => !t.Passed && t.Message!.StartsWith("NotImplementedException", StringComparison.Ordinal));
    }

    [Fact]
    public void Grade_Should_ShowExpectedAndActual_When_TheAnswerIsWrong()
    {
        SandboxRunResult result = Grade("sum-of-evens", "public class Solution { public long SumOfEvens(int[] nums) => 0; }");

        result.Verdict.ShouldBe(Verdicts.WrongAnswer);
        TestOutcome example = result.Tests.Single(t => t.Name == "Example");
        example.Message.ShouldBe("Expected 6 but got 0.");
        example.Details!.Value.GetProperty("expected").GetInt32().ShouldBe(6);
        example.Details.Value.GetProperty("actual").GetInt32().ShouldBe(0);
        result.Tests.Single(t => t.Name == "Empty").Passed.ShouldBeTrue();   // 0 is right for []
    }

    [Fact]
    public void Grade_Should_ReportBudgetExceeded_When_CorrectButAllocating()
    {
        // Correct, but copies the 200k-element input: ~800 KB against the 1 KB budget of "200k elements".
        const string Copying = """
            public class Solution
            {
                public long SumOfEvens(int[] nums)
                {
                    int[] copy = nums.ToArray();
                    long sum = 0;
                    foreach (var n in copy) if ((n & 1) == 0) sum += n;
                    return sum;
                }
            }
            """;

        SandboxRunResult result = Grade("sum-of-evens", Copying);

        result.Verdict.ShouldBe(Verdicts.BudgetExceeded);
        TestOutcome big = result.Tests.Single(t => t.Name == "200k elements");
        big.Passed.ShouldBeFalse();
        big.AllocatedBytes.ShouldBeGreaterThan(800_000);
        big.Message.ShouldNotBeNull().ShouldStartWith("Correct, but over budget: allocations");
        result.Tests.Where(t => t.Name != "200k elements").ShouldAllBe(t => t.Passed);
    }

    [Fact]
    public void Grade_Should_AcceptAnyOrderOfIntervals_When_CompareIsUnorderedNested()
    {
        // Merges correctly but returns the windows in reverse order — fine for unorderedNested.
        const string Reversed = """
            public class Solution
            {
                public int[][] Merge(int[][] windows)
                {
                    if (windows.Length == 0) return [];
                    Array.Sort(windows, (a, b) => a[0].CompareTo(b[0]));
                    var result = new List<int[]> { windows[0] };
                    foreach (var w in windows.AsSpan(1))
                    {
                        var last = result[^1];
                        if (w[0] <= last[1]) last[1] = Math.Max(last[1], w[1]);
                        else result.Add(w);
                    }
                    result.Reverse();
                    return result.ToArray();
                }
            }
            """;

        Grade("merge-intervals", Reversed).Verdict.ShouldBe(Verdicts.Accepted);
    }

    [Fact]
    public void Grade_Should_ReportCompileErrorsWithLineAndColumn_When_CodeDoesNotCompile()
    {
        SandboxRunResult result = Grade("sum-of-evens", "public class Solution\n{\n    public long SumOfEvens(int[] nums) => nums.Sum(;\n}");

        result.Verdict.ShouldBe(Verdicts.CompileError);
        result.CompilerOutput.ShouldNotBeNull().ShouldStartWith("(3,");
        result.Tests.ShouldBeEmpty();
    }

    [Fact]
    public void Grade_Should_ExplainAMissingMethod_When_SignatureIsNotImplemented()
    {
        SandboxRunResult result = Grade("sum-of-evens", "public class Solution { public long Sum(int[] nums) => 0; }");

        result.Verdict.ShouldBe(Verdicts.CompileError);
        result.CompilerOutput.ShouldBe("Solution must have a public method matching: public long SumOfEvens(int[] nums)");
    }

    [Fact]
    public void Grade_Should_RejectOversizeCode_When_Over64Kb()
    {
        string code = "public class Solution { } // " + new string('x', RunnerProtocol.MaxCodeLength);

        SandboxRunResult result = Grade("sum-of-evens", code);

        result.Verdict.ShouldBe(Verdicts.CompileError);
        result.CompilerOutput.ShouldNotBeNull().ShouldContain("64 KB");
    }

    [Fact]
    public void Grade_Should_TreatAMissingReferenceAsTheBundlesFault_When_ATestUsesRef()
    {
        ProblemBundle withoutReference = RepositoryBundles.For("sum-of-evens") with { ReferenceSolution = null };

        Should.Throw<InvalidDataException>(() => AlgorithmsGrader.Grade(
            new SandboxRunRequest(withoutReference, RepositoryBundles.ReferenceOf("sum-of-evens"), IncludeHidden: true)));
    }

    [Fact]
    public void Grade_Should_NotNeedTheReference_When_ARunSkipsTheRefTests()
    {
        // The $ref test is hidden, so a Run never computes it.
        ProblemBundle withoutReference = RepositoryBundles.For("sum-of-evens") with { ReferenceSolution = null };

        AlgorithmsGrader.Grade(new SandboxRunRequest(withoutReference, RepositoryBundles.ReferenceOf("sum-of-evens"), IncludeHidden: false))
            .Verdict.ShouldBe(Verdicts.Accepted);
    }

    [Fact]
    public void Grade_Should_ChargeDeferredWorkToTheBudget_When_TheSolutionYields()
    {
        // CodeRabbit's case: a correct iterator that sleeps 200 ms per window used to pass the 60 ms "50k windows" budget.
        const string SlowIterator = """
            public class Solution
            {
                public IEnumerable<int[]> Merge(int[][] windows)
                {
                    if (windows.Length == 0) yield break;
                    Array.Sort(windows, (a, b) => a[0].CompareTo(b[0]));
                    var last = windows[0];
                    foreach (var w in windows.AsSpan(1).ToArray())
                    {
                        if (w[0] <= last[1]) { last[1] = Math.Max(last[1], w[1]); continue; }
                        System.Threading.Thread.Sleep(200);
                        yield return last;
                        last = w;
                    }
                    yield return last;
                }
            }
            """;

        SandboxRunResult result = Grade("merge-intervals", SlowIterator, includeHidden: false);   // visible tests: 1-2 windows each

        result.Verdict.ShouldBe(Verdicts.Accepted);   // correct answers, materialised and compared
        result.Tests.Single(t => t.Name == "Overlap").ElapsedMicros.ShouldBeGreaterThanOrEqualTo(190_000);   // the sleep is timed
    }
}
