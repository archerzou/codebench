using CodeBench.Worker.Common;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace Worker.IntegrationTests.Sandbox;

/// <summary>
/// 2.9.9: labelled sandboxes older than 5 minutes are removed; anything else is left alone. The test shifts the clock,
/// so every container it creates carries a per-run scope label and every sweep is narrowed to it — a sandbox of another
/// worker or test run on the same Docker engine is never touched.
/// </summary>
public sealed class SandboxJanitorTests : IAsyncLifetime
{
    private readonly IDockerClient _docker = SandboxEnvironment.Docker();
    private readonly string _scopeKey = "codebench.test-run";
    private readonly string _scopeValue = Guid.NewGuid().ToString("N");

    private string Scope => $"{_scopeKey}={_scopeValue}";

    public Task InitializeAsync() => SandboxEnvironment.EnsureImageAsync(_docker);

    public async Task DisposeAsync()
    {
        // Whatever this run created and a test didn't remove (only ever our own scope).
        IList<ContainerListResponse> mine = await _docker.Containers.ListContainersAsync(new ContainersListParameters
        {
            All = true,
            Filters = new Dictionary<string, IDictionary<string, bool>> { ["label"] = new Dictionary<string, bool> { [Scope] = true } }
        });
        foreach (ContainerListResponse container in mine)
        {
            await _docker.Containers.RemoveContainerAsync(container.ID, new ContainerRemoveParameters { Force = true });
        }

        _docker.Dispose();
    }

    private sealed class ShiftedClock(TimeSpan shift) : IDateTimeProvider
    {
        public DateTime UtcNow => DateTime.UtcNow + shift;
    }

    private async Task<string> CreateAsync(bool sandboxLabel)
    {
        var labels = new Dictionary<string, string> { [_scopeKey] = _scopeValue };
        if (sandboxLabel)
        {
            labels[SandboxRunner.SubmissionLabel] = Guid.NewGuid().ToString();
        }

        return (await _docker.Containers.CreateContainerAsync(new CreateContainerParameters { Image = SandboxEnvironment.Image, Labels = labels })).ID;
    }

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
        string sandbox = await CreateAsync(sandboxLabel: true);
        string unlabelled = await CreateAsync(sandboxLabel: false);

        // "Now" is 10 minutes ahead, so our sandbox looks abandoned; our unlabelled container isn't a sandbox.
        using var janitor = new SandboxJanitor(_docker, new ShiftedClock(TimeSpan.FromMinutes(10)), NullLogger<SandboxJanitor>.Instance);
        (await janitor.SweepAsync(CancellationToken.None, Scope)).ShouldBe(1);

        (await ExistsAsync(sandbox)).ShouldBeFalse();
        (await ExistsAsync(unlabelled)).ShouldBeTrue();
    }

    [Fact]
    public async Task SweepAsync_Should_KeepAFreshSandbox_When_ItIsYoungerThanFiveMinutes()
    {
        string fresh = await CreateAsync(sandboxLabel: true);

        using var janitor = new SandboxJanitor(_docker, new ShiftedClock(TimeSpan.Zero), NullLogger<SandboxJanitor>.Instance);
        (await janitor.SweepAsync(CancellationToken.None, Scope)).ShouldBe(0);

        (await ExistsAsync(fresh)).ShouldBeTrue();
    }
}
