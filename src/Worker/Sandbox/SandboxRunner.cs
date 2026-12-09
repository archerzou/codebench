using System.Text;
using System.Text.Json;
using CodeBench.Contracts;
using Docker.DotNet;
using Docker.DotNet.Models;
using Microsoft.Extensions.Options;

namespace CodeBench.Worker.Sandbox;

/// <summary>
/// Runs one job in a throwaway container on the sandbox daemon (2.9.4–2.9.7, guide 03, SB-01/03/04):
/// <list type="number">
/// <item>create with every hardening flag (<see cref="CreateParameters"/>) — no network, read-only root, a small
/// <c>noexec,nosuid</c> <c>/tmp</c>, all capabilities dropped, <c>no-new-privileges</c>, uid 10001, pids/memory
/// (= swap)/CPU limits, the configured OCI runtime;</item>
/// <item>attach, start, write the <see cref="SandboxRunRequest"/> to stdin and close it;</item>
/// <item>read stdout (≤ 1 MB kept) under a wall-clock <c>CancelAfter(TimeoutSeconds)</c> — on expiry the container is
/// killed and the verdict is <c>Timeout</c>; an OOM kill is <c>BudgetExceeded</c>;</item>
/// <item>parse the nonce block (<see cref="RunnerOutput"/>) — anything else is <c>InternalError</c>;</item>
/// <item>force-remove the container in <c>finally</c>, whatever happened.</item>
/// </list>
/// </summary>
internal sealed class SandboxRunner(IDockerClient docker, IOptions<SandboxOptions> options, ILogger<SandboxRunner> logger)
{
    internal const string SubmissionLabel = "codebench.submission";
    internal const string SandboxUser = "10001:10001";
    private const int MaxStderrBytes = 16 * 1024;

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    public async Task<SandboxRunResult> RunAsync(GradeRequested job, ProblemBundle bundle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(bundle);

        SandboxOptions settings = options.Value;
        string image = settings.ImageFor(job.GraderKind)
                       ?? throw new InvalidOperationException($"No sandbox image is configured for grader '{job.GraderKind}'.");

        CreateContainerResponse created = await docker.Containers.CreateContainerAsync(
            CreateParameters(image, job, settings), cancellationToken);
        try
        {
            return await RunContainerAsync(created.ID, job, bundle, cancellationToken);
        }
        finally
        {
            await RemoveAsync(created.ID);
        }
    }

    /// <summary>The container definition — every SB-01 control in one place (unit-tested flag by flag).</summary>
    internal static CreateContainerParameters CreateParameters(string image, GradeRequested job, SandboxOptions settings)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(settings);

        long memoryBytes = job.MemoryMb * 1024L * 1024L;
        return new CreateContainerParameters
        {
            Image = image,
            User = SandboxUser,
            AttachStdin = true,
            AttachStdout = true,
            AttachStderr = true,
            OpenStdin = true,
            StdinOnce = true,
            Tty = false,
            NetworkDisabled = true,
            Labels = new Dictionary<string, string> { [SubmissionLabel] = job.SubmissionId.ToString() },
            HostConfig = new HostConfig
            {
                NetworkMode = "none",
                ReadonlyRootfs = true,
                Tmpfs = new Dictionary<string, string> { ["/tmp"] = $"rw,noexec,nosuid,nodev,size={settings.TmpfsMb}m" },
                CapDrop = ["ALL"],
                SecurityOpt = ["no-new-privileges"],
                PidsLimit = settings.PidsLimit,
                Memory = memoryBytes,
                MemorySwap = memoryBytes,   // == Memory: no swap
                NanoCPUs = (long)(settings.Cpus * 1_000_000_000),
                Runtime = settings.Runtime,
                AutoRemove = false          // removed by us in finally, after reading the exit state
            }
        };
    }

    private async Task<SandboxRunResult> RunContainerAsync(string id, GradeRequested job, ProblemBundle bundle, CancellationToken cancellationToken)
    {
        using MultiplexedStream stream = await docker.Containers.AttachContainerAsync(id, new ContainerAttachParameters
        {
            Stream = true,
            Stdin = true,
            Stdout = true,
            Stderr = true
        }, cancellationToken);

        await docker.Containers.StartContainerAsync(id, new ContainerStartParameters(), cancellationToken);

        using var wallClock = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        wallClock.CancelAfter(TimeSpan.FromSeconds(job.TimeoutSeconds));

        Output output;
        try
        {
            byte[] input = JsonSerializer.SerializeToUtf8Bytes(new SandboxRunRequest(bundle, job.Code, job.IncludeHidden), WireJson);
            await stream.WriteAsync(input, 0, input.Length, wallClock.Token);
            stream.CloseWrite();

            output = await ReadAsync(stream, wallClock.Token);
            await docker.Containers.WaitContainerAsync(id, wallClock.Token);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation(exception, "Submission {SubmissionId} hit the {Seconds} s wall clock; killing its sandbox", job.SubmissionId, job.TimeoutSeconds);
            await KillAsync(id);
            return new SandboxRunResult(Verdicts.Timeout, null, []);
        }

        ContainerInspectResponse state = await docker.Containers.InspectContainerAsync(id, cancellationToken);
        if (state.State?.OOMKilled == true)
        {
            logger.LogInformation("Submission {SubmissionId} exceeded {MemoryMb} MB and was OOM-killed", job.SubmissionId, job.MemoryMb);
            return new SandboxRunResult(Verdicts.BudgetExceeded, $"Killed: the program exceeded the {job.MemoryMb} MB memory limit.", []);
        }

        if (RunnerOutput.TryParse(output.Stdout, output.Truncated, out SandboxRunResult? result, out string? reason))
        {
            return result!;
        }

        logger.LogWarning(
            "Sandbox output for {SubmissionId} rejected ({Reason}); exit code {ExitCode}; stderr: {Stderr}",
            job.SubmissionId, reason, state.State?.ExitCode, output.Stderr);
        return new SandboxRunResult(Verdicts.InternalError, null, []);
    }

    /// <summary>Reads until the container closes its output. Keeps ≤ 1 MB of stdout but keeps draining, so a flood can't block it.</summary>
    private static async Task<Output> ReadAsync(MultiplexedStream stream, CancellationToken cancellationToken)
    {
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        bool truncated = false;
        byte[] buffer = new byte[81_920];

        while (true)
        {
            MultiplexedStream.ReadResult read = await stream.ReadOutputAsync(buffer, 0, buffer.Length, cancellationToken);
            if (read.EOF)
            {
                break;
            }

            if (read.Target == MultiplexedStream.TargetStream.StandardOut)
            {
                int room = RunnerProtocol.MaxOutputBytes - (int)stdout.Length;
                await stdout.WriteAsync(buffer.AsMemory(0, Math.Min(room, read.Count)), cancellationToken);
                truncated |= read.Count > room;
            }
            else if (read.Target == MultiplexedStream.TargetStream.StandardError && stderr.Length < MaxStderrBytes)
            {
                await stderr.WriteAsync(buffer.AsMemory(0, (int)Math.Min(MaxStderrBytes - stderr.Length, read.Count)), cancellationToken);
            }
        }

        return new Output(Encoding.UTF8.GetString(stdout.GetBuffer(), 0, (int)stdout.Length), truncated,
            Encoding.UTF8.GetString(stderr.GetBuffer(), 0, (int)stderr.Length));
    }

    private async Task KillAsync(string id)
    {
        try
        {
            await docker.Containers.KillContainerAsync(id, new ContainerKillParameters(), CancellationToken.None);
        }
        catch (DockerApiException exception)
        {
            logger.LogDebug(exception, "Kill of sandbox {ContainerId} failed (already exited?)", id);
        }
    }

    /// <summary>SB-03: always, with no cancellation token — a shutting-down worker still cleans up.</summary>
    private async Task RemoveAsync(string id)
    {
        try
        {
            await docker.Containers.RemoveContainerAsync(id, new ContainerRemoveParameters { Force = true }, CancellationToken.None);
        }
#pragma warning disable CA1031 // Cleanup must never mask the result; the janitor removes anything left behind.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogWarning(exception, "Could not remove sandbox {ContainerId}; the janitor will", id);
        }
    }

    private sealed record Output(string Stdout, bool Truncated, string Stderr);
}
