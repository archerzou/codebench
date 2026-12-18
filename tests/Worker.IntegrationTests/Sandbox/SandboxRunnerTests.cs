using System.Diagnostics;
using CodeBench.Contracts;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Docker.DotNet.Models;

namespace Worker.IntegrationTests.Sandbox;

/// <summary>
/// 2.9.4–2.9.7 on a real Docker engine with the real sandbox image and every hardening flag: verdicts come back through
/// the nonce block; the wall clock kills an infinite loop (Timeout); the memory limit kills a hog (BudgetExceeded); the
/// root filesystem is read-only; and the container is gone afterwards, whatever happened.
/// </summary>
public sealed class SandboxRunnerTests : IAsyncLifetime
{
    private const string Reference = "public class Solution { public long SumOfEvens(int[] nums) { long s = 0; foreach (var n in nums) if ((n & 1) == 0) s += n; return s; } }";

    private readonly IDockerClient _docker = SandboxEnvironment.Docker();

    /// <summary>What the worker logged during the run (exit code, stderr, rejection reason): printed by failing asserts.</summary>
    private readonly CapturingLogger<SandboxRunner> _log = new();

    public Task InitializeAsync() => SandboxEnvironment.EnsureImageAsync(_docker);

    public Task DisposeAsync()
    {
        _docker.Dispose();
        return Task.CompletedTask;
    }

    private async Task<(SandboxRunResult Result, TimeSpan Took)> RunAsync(GradeRequested job)
    {
        var clock = Stopwatch.StartNew();
        SandboxRunResult result = await SandboxEnvironment.Runner(_docker, _log).RunAsync(job, SandboxEnvironment.SumOfEvens(), CancellationToken.None);
        return (result, clock.Elapsed);
    }

    private async Task ShouldBeRemovedAsync(GradeRequested job)
    {
        IList<ContainerListResponse> left = await _docker.Containers.ListContainersAsync(new ContainersListParameters
        {
            All = true,
            Filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["label"] = new Dictionary<string, bool> { [$"{SandboxRunner.SubmissionLabel}={job.SubmissionId}"] = true }
            }
        });
        left.ShouldBeEmpty();   // SB-03: force-removed in finally
    }

    [Fact]
    public async Task RunAsync_Should_GradeInAHardenedContainerAndRemoveIt_When_CodeIsCorrect()
    {
        GradeRequested job = SandboxEnvironment.Job(Reference);

        (SandboxRunResult result, _) = await RunAsync(job);

        result.Verdict.ShouldBe(Verdicts.Accepted);
        result.Tests.Select(t => t.Name).ShouldBe(["Example", "200k elements"]);
        await ShouldBeRemovedAsync(job);
    }

    [Fact]
    public async Task RunAsync_Should_ReportWrongAnswer_When_CodeIsWrong()
    {
        (SandboxRunResult result, _) = await RunAsync(SandboxEnvironment.Job("public class Solution { public long SumOfEvens(int[] nums) => 0; }"));

        result.Verdict.ShouldBe(Verdicts.WrongAnswer);
        result.Tests[0].Message.ShouldBe("Expected 6 but got 0.");
    }

    [Fact]
    public async Task RunAsync_Should_KillTheContainerAtTheWallClock_When_CodeNeverReturns()
    {
        GradeRequested job = SandboxEnvironment.Job("public class Solution { public long SumOfEvens(int[] nums) { while (true) { } } }", timeoutSeconds: 4);

        (SandboxRunResult result, TimeSpan took) = await RunAsync(job);

        result.Verdict.ShouldBe(Verdicts.Timeout);
        took.ShouldBeLessThan(TimeSpan.FromSeconds(15));   // 4 s wall clock + kill + remove, not "forever"
        await ShouldBeRemovedAsync(job);
    }

    [Fact]
    public async Task RunAsync_Should_ReportBudgetExceeded_When_TheMemoryLimitKillsTheProcess()
    {
        // Keeps every block reachable, so the GC can't help. The worker caps the managed heap at 60 % of the limit
        // (SandboxRunner.ManagedHeapLimitEnv), so this normally ends in the runner's OutOfMemoryException handler, well
        // before the cgroup OOM killer — whose kill the daemon doesn't always flag on a loaded CI runner (that path gave
        // InternalError; OomKillConfirmedAsync still covers a late flag). On failure the worker's log says what happened.
        const string Hog = """
            public class Solution
            {
                public long SumOfEvens(int[] nums)
                {
                    var keep = new List<byte[]>();
                    while (true) { var block = new byte[16 * 1024 * 1024]; Array.Fill(block, (byte)1); keep.Add(block); }
                }
            }
            """;
        GradeRequested job = SandboxEnvironment.Job(Hog, memoryMb: 128);

        (SandboxRunResult result, _) = await RunAsync(job);

        result.Verdict.ShouldBe(Verdicts.BudgetExceeded, _log.Text);
        result.CompilerOutput.ShouldNotBeNull(_log.Text).ShouldContain("memory limit");
        await ShouldBeRemovedAsync(job);
    }

    [Fact]
    public async Task RunAsync_Should_ReportBudgetExceeded_When_TheManagedHeapLimitIsHit()
    {
        // One allocation bigger than the GC heap hard limit: OutOfMemoryException on every host, before the cgroup
        // notices — the path CI took for the test above. Must not become InternalError. The array escapes into a static
        // (else .NET 10's JIT folds `new byte[n].Length` and never allocates).
        const string Huge = """
            public class Solution
            {
                public static byte[] Kept = [];
                public long SumOfEvens(int[] nums) { Kept = new byte[512 * 1024 * 1024 + nums.Length]; return Kept.LongLength; }
            }
            """;
        GradeRequested job = SandboxEnvironment.Job(Huge, memoryMb: 128);

        (SandboxRunResult result, _) = await RunAsync(job);

        result.Verdict.ShouldBe(Verdicts.BudgetExceeded, _log.Text);
        result.CompilerOutput.ShouldNotBeNull().ShouldContain("memory limit");
        await ShouldBeRemovedAsync(job);
    }

    [Fact]
    public async Task RunAsync_Should_KeepTheRootFilesystemReadOnly_When_CodeWritesOutsideTmp()
    {
        const string Writer = """
            public class Solution
            {
                public long SumOfEvens(int[] nums) { System.IO.File.WriteAllText("/opt/runner/pwned.txt", "x"); return 6; }
            }
            """;

        (SandboxRunResult result, _) = await RunAsync(SandboxEnvironment.Job(Writer));

        result.Verdict.ShouldBe(Verdicts.WrongAnswer);
        result.Tests[0].Message.ShouldNotBeNull().ShouldMatch("(Read-only file system|Access to the path .* is denied)");
    }
}
