using CodeBench.Contracts;
using CodeBench.Worker.Sandbox;
using Docker.DotNet.Models;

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
}
