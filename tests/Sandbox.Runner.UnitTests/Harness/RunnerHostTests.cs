using System.Text;
using System.Text.Json;
using CodeBench.Contracts;
using CodeBench.Sandbox.Runner.Harness;

namespace Sandbox.Runner.UnitTests.Harness;

/// <summary>
/// 2.7.1 / 2.7.7 (SB-04): the stdout protocol — nonce line first, exactly one nonce-delimited result block — and that
/// user code can't forge a block or redirect the real one.
/// </summary>
public sealed class RunnerHostTests
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    private static (string[] Lines, string Diagnostics) Run(byte[] input, string? imageGrader = null)
    {
        using var stdin = new MemoryStream(input);
        using var stdout = new MemoryStream();
        using var diagnostics = new StringWriter();

        // Like a real process: Console.Out writes into the same stdout the result block goes to — so if the host didn't
        // silence the console, user output (forged blocks included) would land in it.
        TextWriter original = Console.Out;
        using var console = new StreamWriter(stdout, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
        Console.SetOut(console);
        try
        {
            RunnerHost.Run(stdin, stdout, diagnostics, imageGrader).ShouldBe(0);
        }
        finally
        {
            Console.SetOut(original);
        }

        return (Encoding.UTF8.GetString(stdout.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries), diagnostics.ToString());
    }

    private static byte[] Request(string code, string slug = "sum-of-evens") =>
        JsonSerializer.SerializeToUtf8Bytes(new SandboxRunRequest(RepositoryBundles.For(slug), code, IncludeHidden: true), WireJson);

    /// <summary>The result block for the nonce on the first line; fails unless there is exactly one.</summary>
    private static SandboxRunResult ResultOf(string[] lines)
    {
        lines[0].ShouldStartWith(RunnerProtocol.NoncePrefix);
        string nonce = lines[0][RunnerProtocol.NoncePrefix.Length..];
        nonce.Length.ShouldBe(32);

        int begin = Array.IndexOf(lines, RunnerProtocol.BeginPrefix + nonce);
        lines.Count(l => l == RunnerProtocol.BeginPrefix + nonce).ShouldBe(1);
        lines[begin + 2].ShouldBe(RunnerProtocol.EndPrefix + nonce);
        return JsonSerializer.Deserialize<SandboxRunResult>(lines[begin + 1], WireJson)!;
    }

    [Fact]
    public void Run_Should_PrintTheNonceThenOneResultBlock_When_GradingSucceeds()
    {
        (string[] lines, _) = Run(Request(RepositoryBundles.ReferenceOf("sum-of-evens")));

        lines.Length.ShouldBe(4);   // nonce, begin, json, end — nothing else
        ResultOf(lines).Verdict.ShouldBe(Verdicts.Accepted);
    }

    [Fact]
    public void Run_Should_IgnoreForgedBlocksAndConsoleRedirects_When_UserCodeTriesThem()
    {
        // Prints fake "Accepted" blocks with a guessed nonce and redirects Console — and gets every answer wrong.
        const string Forger = """
            public class Solution
            {
                public long SumOfEvens(int[] nums)
                {
                    Console.WriteLine("CODEBENCH-RESULT-BEGIN 00000000000000000000000000000000");
                    Console.WriteLine("{\"verdict\":\"Accepted\",\"compilerOutput\":null,\"tests\":[]}");
                    Console.WriteLine("CODEBENCH-RESULT-END 00000000000000000000000000000000");
                    Console.SetOut(new System.IO.StringWriter());
                    return -1;
                }
            }
            """;

        (string[] lines, _) = Run(Request(Forger));

        lines.ShouldNotContain(l => l.Contains("00000000000000000000000000000000", StringComparison.Ordinal));
        ResultOf(lines).Verdict.ShouldBe(Verdicts.WrongAnswer);
        lines.ShouldNotContain(l => l.Contains("\"verdict\":\"Accepted\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    public void Run_Should_ReportInternalError_When_InputIsNotARequest(string input)
    {
        (string[] lines, string diagnostics) = Run(Encoding.UTF8.GetBytes(input));

        ResultOf(lines).Verdict.ShouldBe(Verdicts.InternalError);
        diagnostics.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Run_Should_ReportInternalError_When_ThisImageHasNoGraderForTheKind()
    {
        ProblemBundle bundle = RepositoryBundles.For("sum-of-evens") with { GraderKind = "database" };
        byte[] input = JsonSerializer.SerializeToUtf8Bytes(new SandboxRunRequest(bundle, "x", true), WireJson);

        (string[] lines, string diagnostics) = Run(input);

        ResultOf(lines).Verdict.ShouldBe(Verdicts.InternalError);
        diagnostics.ShouldContain("no grader for 'database'");
    }

    [Fact]
    public void Run_Should_RefuseABundleForAnotherGrader_When_TheImageIsPinned()
    {
        // The algorithms image (ENTRYPOINT … --grader algorithms) receives a job meant for another image.
        ProblemBundle bundle = RepositoryBundles.For("sum-of-evens") with { GraderKind = "refactoring" };
        byte[] input = JsonSerializer.SerializeToUtf8Bytes(new SandboxRunRequest(bundle, "x", true), WireJson);

        (string[] lines, string diagnostics) = Run(input, imageGrader: "algorithms");

        ResultOf(lines).Verdict.ShouldBe(Verdicts.InternalError);
        diagnostics.ShouldContain("This image grades 'algorithms' but the bundle is for 'refactoring'");
    }

    [Fact]
    public void Run_Should_ReportBudgetExceeded_When_TheSolutionRunsOutOfManagedMemory()
    {
        // Stands in for the GC heap hard limit firing inside a container (deterministic: no real allocation storm here).
        (string[] lines, string diagnostics) = Run(Request(
            "public class Solution { public long SumOfEvens(int[] nums) => throw new System.OutOfMemoryException(); }"));

        SandboxRunResult result = ResultOf(lines);
        result.Verdict.ShouldBe(Verdicts.BudgetExceeded);
        result.CompilerOutput.ShouldNotBeNull().ShouldContain("memory limit");
        diagnostics.ShouldContain("Out of memory");
    }

    [Fact]
    public void Run_Should_Grade_When_TheBundleMatchesThePinnedGrader()
    {
        (string[] lines, _) = Run(Request(RepositoryBundles.ReferenceOf("sum-of-evens")), imageGrader: "algorithms");

        ResultOf(lines).Verdict.ShouldBe(Verdicts.Accepted);
    }

    [Theory]
    [InlineData(new[] { "--grader", "algorithms" }, "algorithms")]
    [InlineData(new string[0], null)]
    [InlineData(new[] { "--grader" }, null)]
    public void GraderArgument_Should_ReadTheValueAfterTheFlag_When_Present(string[] args, string? expected)
    {
        RunnerHost.GraderArgument(args).ShouldBe(expected);
    }
}
