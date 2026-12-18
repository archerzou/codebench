using CodeBench.Contracts;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Worker.UnitTests.Sandbox;

/// <summary>2.9.4 / SB-01: every hardening control on the container definition, flag by flag.</summary>
public sealed class SandboxRunnerTests
{
    private static readonly GradeRequested Job = new(Guid.NewGuid(), "sum-of-evens", 1, "algorithms", true, "code", TimeoutSeconds: 10, MemoryMb: 256);

    private static CreateContainerParameters Parameters(SandboxOptions? options = null) =>
        SandboxRunner.CreateParameters("codebench-sandbox-algorithms:dev", Job, options ?? new SandboxOptions());

    [Fact]
    public void CreateParameters_Should_IsolateTheNetwork_When_Built()
    {
        CreateContainerParameters p = Parameters();

        p.NetworkDisabled.ShouldBe(true);
        p.HostConfig!.NetworkMode.ShouldBe("none");
    }

    [Fact]
    public void CreateParameters_Should_LockDownTheFilesystemAndPrivileges_When_Built()
    {
        HostConfig host = Parameters().HostConfig!;

        host.ReadonlyRootfs.ShouldBeTrue();
        host.Tmpfs!["/tmp"].Split(',').ShouldBe(["rw", "noexec", "nosuid", "nodev", "size=64m"], ignoreOrder: true);
        host.CapDrop.ShouldBe(["ALL"]);
        host.SecurityOpt.ShouldBe(["no-new-privileges"]);
        Parameters().User.ShouldBe("10001:10001");
    }

    [Fact]
    public void CreateParameters_Should_LimitResourcesFromTheJob_When_Built()
    {
        HostConfig host = Parameters(new SandboxOptions { PidsLimit = 64, Cpus = 0.5, Runtime = "runsc" }).HostConfig!;

        host.Memory.ShouldBe(256L * 1024 * 1024);
        host.MemorySwap.ShouldBe(host.Memory);   // no swap
        host.PidsLimit.ShouldBe(64);
        host.NanoCPUs.ShouldBe(500_000_000);
        host.Runtime.ShouldBe("runsc");
        host.AutoRemove.ShouldBe(false);         // we read the exit state, then remove in finally
    }

    [Fact]
    public void CreateParameters_Should_CapTheManagedHeapBelowTheMemoryLimit_When_Built()
    {
        // A hog must hit the runtime's heap limit (reported by the runner) before the kernel's cgroup OOM kill.
        Parameters().Env.ShouldBe(["DOTNET_GCHeapHardLimitPercent=0x3C"]);
        Convert.ToInt32("3C", 16).ShouldBe(SandboxRunner.ManagedHeapLimitPercent);
    }

    [Fact]
    public void CreateParameters_Should_LabelAndWireStdin_When_Built()
    {
        CreateContainerParameters p = Parameters();

        p.Labels![SandboxRunner.SubmissionLabel].ShouldBe(Job.SubmissionId.ToString());   // the janitor's filter
        p.OpenStdin.ShouldBeTrue();
        p.StdinOnce.ShouldBeTrue();
        p.Tty.ShouldBeFalse();                    // multiplexed stdout/stderr
        p.Image.ShouldBe("codebench-sandbox-algorithms:dev");
    }

    [Theory]
    [InlineData("algorithms", "img:1")]
    [InlineData("database", null)]   // empty = not graded by this deployment
    [InlineData("refactoring", null)]
    public void ImageFor_Should_ReturnTheConfiguredImage_When_Present(string kind, string? expected)
    {
        var options = new SandboxOptions { Images = new() { ["algorithms"] = " img:1 ", ["database"] = "" } };

        options.ImageFor(kind).ShouldBe(expected);
    }

    [Fact]
    public void CreateParameters_Should_RefuseAZeroCpuQuota_When_CpusIsTooSmall()
    {
        // 0.0000000005 CPUs would become NanoCPUs = 0, which Docker treats as "no limit".
        Should.Throw<ArgumentOutOfRangeException>(() => Parameters(new SandboxOptions { Cpus = 0.0000000005 }));
        Parameters(new SandboxOptions { Cpus = SandboxOptions.MinCpus }).HostConfig!.NanoCPUs.ShouldBe(10_000_000);
    }

    /// <summary>A stream with no output that only ends when cancelled — a program that never finishes.</summary>
    private sealed class SilentStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private static (SandboxRunner Runner, IContainerOperations Containers) MockedRunner(SandboxOptions? options = null)
    {
        IDockerClient docker = Substitute.For<IDockerClient>();
        IContainerOperations containers = Substitute.For<IContainerOperations>();
        docker.Containers.Returns(containers);
        containers.CreateContainerAsync(Arg.Any<CreateContainerParameters>(), Arg.Any<CancellationToken>())
            .Returns(new CreateContainerResponse { ID = "c1" });
        SandboxOptions settings = options ?? new SandboxOptions { Images = new() { ["algorithms"] = "img" } };
        return (new SandboxRunner(docker, Options.Create(settings), NullLogger<SandboxRunner>.Instance), containers);
    }

    private static ProblemBundle Bundle() =>
        new("sum-of-evens", 1, "algorithms", "public long SumOfEvens(int[] nums)", new BundleLimits(1, 256), [], null, null, null, null, null);

    [Fact]
    public async Task RunAsync_Should_KeepTheTimeoutVerdict_When_KillingTheContainerFails()
    {
        (SandboxRunner runner, IContainerOperations containers) = MockedRunner();
        containers.AttachContainerAsync("c1", Arg.Any<ContainerAttachParameters>(), Arg.Any<CancellationToken>())
            .Returns(_ => new MultiplexedStream(new SilentStream(), false));
        containers.KillContainerAsync("c1", Arg.Any<ContainerKillParameters>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new HttpRequestException("daemon connection reset"));   // a transport error, not a DockerApiException

        SandboxRunResult result = await runner.RunAsync(Job with { TimeoutSeconds = 1 }, Bundle(), CancellationToken.None);

        result.Verdict.ShouldBe(Verdicts.Timeout);
        await containers.Received(1).RemoveContainerAsync("c1", Arg.Is<ContainerRemoveParameters>(p => p.Force == true), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_Should_GiveUpOnAHungAttachAndStillRemove_When_TheStartupDeadlinePasses()
    {
        (SandboxRunner runner, IContainerOperations containers) = MockedRunner(
            new SandboxOptions { Images = new() { ["algorithms"] = "img" }, StartupTimeoutSeconds = 1 });
        containers.AttachContainerAsync("c1", Arg.Any<ContainerAttachParameters>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Delay(Timeout.Infinite, call.ArgAt<CancellationToken>(2));   // the daemon never answers
                return new MultiplexedStream(new SilentStream(), false);
            });

        await Should.ThrowAsync<TimeoutException>(() => runner.RunAsync(Job, Bundle(), CancellationToken.None));

        await containers.Received(1).RemoveContainerAsync("c1", Arg.Any<ContainerRemoveParameters>(), Arg.Any<CancellationToken>());
        await containers.DidNotReceiveWithAnyArgs().StartContainerAsync(default!, default!, default);
    }

    [Fact]
    public async Task OomKillConfirmedAsync_Should_BeTrue_When_TheDaemonSetsTheOomFlagAfterTheExit()
    {
        (SandboxRunner runner, IContainerOperations containers) = MockedRunner();
        containers.InspectContainerAsync("c1", Arg.Any<CancellationToken>())
            .Returns(Inspected(oomKilled: false), Inspected(oomKilled: true));

        (await runner.OomKillConfirmedAsync("c1", TimeSpan.FromSeconds(5), CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task OomKillConfirmedAsync_Should_BeFalse_When_TheFlagNeverComes()
    {
        // Exit 137 without the kernel's flag, e.g. learner code calling Environment.Exit(137): stays InternalError.
        (SandboxRunner runner, IContainerOperations containers) = MockedRunner();
        containers.InspectContainerAsync("c1", Arg.Any<CancellationToken>()).Returns(Inspected(oomKilled: false));

        (await runner.OomKillConfirmedAsync("c1", TimeSpan.FromMilliseconds(700), CancellationToken.None)).ShouldBeFalse();
        await containers.ReceivedWithAnyArgs().InspectContainerAsync(default!, default);
    }

    private static ContainerInspectResponse Inspected(bool oomKilled) =>
        new() { State = new State { OOMKilled = oomKilled, ExitCode = 137 } };
}
