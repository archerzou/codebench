using CodeBench.Worker.Common;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace Worker.IntegrationTests.Sandbox;

/// <summary>2.9.9: labelled sandboxes older than 5 minutes are removed; anything else is left alone.</summary>
public sealed class SandboxJanitorTests : IAsyncLifetime
{
    private readonly IDockerClient _docker = SandboxEnvironment.Docker();

    public Task InitializeAsync() => SandboxEnvironment.EnsureImageAsync(_docker);

    public Task DisposeAsync()
    {
        _docker.Dispose();
        return Task.CompletedTask;
    }

    private sealed class ShiftedClock(TimeSpan shift) : IDateTimeProvider
    {
        public DateTime UtcNow => DateTime.UtcNow + shift;
    }

    private async Task<string> CreateAsync(Dictionary<string, string> labels) =>
        (await _docker.Containers.CreateContainerAsync(new CreateContainerParameters { Image = SandboxEnvironment.Image, Labels = labels })).ID;

    private async Task<bool> ExistsAsync(string id)
    {
        try
        {
            await _docker.Containers.InspectContainerAsync(id);
            return true;
        }
        catch (DockerContainerNotFoundException)
        {
            return false;
        }
    }

    [Fact]
    public async Task SweepAsync_Should_RemoveOnlyStaleSandboxes_When_Run()
    {
        string sandbox = await CreateAsync(new() { [SandboxRunner.SubmissionLabel] = Guid.NewGuid().ToString() });
        string unrelated = await CreateAsync(new() { ["codebench.test"] = "keep-me" });
        try
        {
            // "Now" is 10 minutes ahead, so the sandbox looks abandoned; the unrelated container has no sandbox label.
            using var janitor = new SandboxJanitor(_docker, new ShiftedClock(TimeSpan.FromMinutes(10)), NullLogger<SandboxJanitor>.Instance);
            (await janitor.SweepAsync(CancellationToken.None)).ShouldBeGreaterThanOrEqualTo(1);

            (await ExistsAsync(sandbox)).ShouldBeFalse();
            (await ExistsAsync(unrelated)).ShouldBeTrue();

            // A fresh sandbox (current clock) is left alone.
            string fresh = await CreateAsync(new() { [SandboxRunner.SubmissionLabel] = Guid.NewGuid().ToString() });
            using var current = new SandboxJanitor(_docker, new ShiftedClock(TimeSpan.Zero), NullLogger<SandboxJanitor>.Instance);
            await current.SweepAsync(CancellationToken.None);
            (await ExistsAsync(fresh)).ShouldBeTrue();
            await _docker.Containers.RemoveContainerAsync(fresh, new ContainerRemoveParameters { Force = true });
        }
        finally
        {
            await _docker.Containers.RemoveContainerAsync(unrelated, new ContainerRemoveParameters { Force = true });
        }
    }
}
