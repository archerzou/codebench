using CodeBench.Worker.Common;
using Docker.DotNet;
using Docker.DotNet.Models;

namespace CodeBench.Worker.Sandbox;

/// <summary>
/// Every minute, force-removes sandbox containers (label <c>codebench.submission</c>) older than
/// <see cref="MaxAge"/> (2.9.9, SB-03) — left behind if a worker crashed between create and its <c>finally</c>.
/// A healthy run lasts seconds, so nothing in use is ever that old.
/// </summary>
internal sealed class SandboxJanitor(IDockerClient docker, IDateTimeProvider clock, ILogger<SandboxJanitor> logger) : BackgroundService
{
    internal static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>Removes stale sandboxes once; returns how many.</summary>
    internal async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        IList<ContainerListResponse> containers = await docker.Containers.ListContainersAsync(new ContainersListParameters
        {
            All = true,
            Filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["label"] = new Dictionary<string, bool> { [SandboxRunner.SubmissionLabel] = true }
            }
        }, cancellationToken);

        DateTime cutoff = clock.UtcNow - MaxAge;
        int removed = 0;
        foreach (ContainerListResponse container in containers.Where(c => c.Created.ToUniversalTime() < cutoff))
        {
            try
            {
                await docker.Containers.RemoveContainerAsync(container.ID, new ContainerRemoveParameters { Force = true }, cancellationToken);
                removed++;
                logger.LogWarning(
                    "Removed stale sandbox {ContainerId} for submission {SubmissionId} (created {Created:o})",
                    container.ID, container.Labels?.TryGetValue(SandboxRunner.SubmissionLabel, out string? submission) == true ? submission : "?", container.Created);
            }
            catch (DockerContainerNotFoundException)
            {
                // removed meanwhile (its own finally won the race)
            }
        }

        return removed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Daemon unreachable: try again next minute.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogWarning(exception, "Sandbox janitor sweep failed");
            }
        }
    }
}
