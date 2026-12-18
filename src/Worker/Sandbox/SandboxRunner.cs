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
/// killed and the verdict is <c>Timeout</c>; an OOM kill is <c>BudgetExceeded</c> (also when the daemon misses the OOM
/// flag at exit and sets it a moment later: <see cref="OomKillConfirmedAsync"/>);</item>
/// <item>parse the nonce block (<see cref="RunnerOutput"/>) — anything else is <c>InternalError</c>;</item>
/// <item>force-remove the container in <c>finally</c>, whatever happened.</item>
/// </list>
/// </summary>
internal sealed class SandboxRunner(IDockerClient docker, IOptions<SandboxOptions> options, ILogger<SandboxRunner> logger)
{
    internal const string SubmissionLabel = "codebench.submission";
    internal const string SandboxUser = "10001:10001";
    private const int MaxStderrBytes = 16 * 1024;
    private const long SigKillExitCode = 137;   // 128 + SIGKILL

    /// <summary>
    /// The runner's managed heap may use this share of the container's memory limit (the .NET default is 75 %). A memory
    /// hog then hits the heap limit — a catchable <c>OutOfMemoryException</c> the runner reports as <c>BudgetExceeded</c> in
    /// its own result — well before the cgroup limit, whose kernel OOM kill the daemon doesn't always flag (seen on loaded
    /// CI runners: no result, no <c>OOMKilled</c> → <c>InternalError</c>). The rest is headroom for the runtime and Roslyn.
    /// </summary>
    internal const int ManagedHeapLimitPercent = 60;

    /// <summary>The runtime reads GC settings from the environment as hex: 60 % → <c>0x3C</c>.</summary>
    internal const string ManagedHeapLimitEnv = "DOTNET_GCHeapHardLimitPercent=0x3C";

    /// <summary>Kill and remove are bounded too, so cleanup itself can't hang a grading slot (the janitor catches leftovers).</summary>
    internal static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How long a SIGKILLed sandbox's late OOM flag is awaited (<see cref="OomKillConfirmedAsync"/>), and how often it is polled.</summary>
    private static readonly TimeSpan OomFlagWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan OomFlagPoll = TimeSpan.FromMilliseconds(200);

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
        long nanoCpus = (long)(settings.Cpus * 1_000_000_000);
        if (nanoCpus < (long)(SandboxOptions.MinCpus * 1_000_000_000))
        {
            throw new ArgumentOutOfRangeException(nameof(settings), settings.Cpus, "A sandbox needs a CPU limit of at least 0.01 CPUs (SB-01).");
        }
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
            Env = [ManagedHeapLimitEnv],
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
                NanoCPUs = nanoCpus,
                Runtime = settings.Runtime,
                AutoRemove = false          // removed by us in finally, after reading the exit state
            }
        };
    }

    private async Task<SandboxRunResult> RunContainerAsync(string id, GradeRequested job, ProblemBundle bundle, CancellationToken cancellationToken)
    {
        // Start-up has its own deadline (Sandbox:StartupTimeoutSeconds): a daemon that accepts attach/start and never
        // answers can't hold a grading slot, and the learner's wall clock only starts once their program is running.
        var startupTimeout = TimeSpan.FromSeconds(options.Value.StartupTimeoutSeconds);
        MultiplexedStream stream;
        using (var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            startup.CancelAfter(startupTimeout);
            try
            {
                stream = await docker.Containers.AttachContainerAsync(id, new ContainerAttachParameters
                {
                    Stream = true,
                    Stdin = true,
                    Stdout = true,
                    Stderr = true
                }, startup.Token);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Sandbox {id} could not be attached within {startupTimeout.TotalSeconds:F0} s.", exception);
            }

            try
            {
                await docker.Containers.StartContainerAsync(id, new ContainerStartParameters(), startup.Token);
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                stream.Dispose();
                throw new TimeoutException($"Sandbox {id} did not start within {startupTimeout.TotalSeconds:F0} s.", exception);
            }
            catch
            {
                stream.Dispose();   // then let the failure reach the consumer's retry
                throw;
            }
        }

        using (stream)
        {
            return await RunStartedAsync(id, stream, job, bundle, cancellationToken);
        }
    }

    private async Task<SandboxRunResult> RunStartedAsync(
        string id, MultiplexedStream stream, GradeRequested job, ProblemBundle bundle, CancellationToken cancellationToken)
    {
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
            return MemoryExceeded(job.MemoryMb);
        }

        if (RunnerOutput.TryParse(output.Stdout, output.Truncated, out SandboxRunResult? result, out string? reason))
        {
            return result!;
        }

        if (state.State?.ExitCode == SigKillExitCode && await OomKillConfirmedAsync(id, OomFlagWait, cancellationToken))
        {
            logger.LogInformation(
                "Submission {SubmissionId} exceeded {MemoryMb} MB; the OOM flag arrived after the exit", job.SubmissionId, job.MemoryMb);
            return MemoryExceeded(job.MemoryMb);
        }

        logger.LogWarning(
            "Sandbox output for {SubmissionId} rejected ({Reason}); exit code {ExitCode}; stderr: {Stderr}",
            job.SubmissionId, reason, state.State?.ExitCode, output.Stderr);
        return new SandboxRunResult(Verdicts.InternalError, null, []);
    }

    /// <summary>
    /// A SIGKILLed sandbox (exit 137) with no result block and <c>OOMKilled</c> still false. Under cgroup v2 the daemon can
    /// process the exit before the kernel's OOM event and set the flag only when that event lands (seen on a loaded CI
    /// runner). So re-inspect for a short, bounded while. Only the daemon's flag counts as evidence of a memory kill. The
    /// exit code alone does not: learner code can <c>Environment.Exit(137)</c>, and it can write anything to stderr. With
    /// no flag, the caller keeps <c>InternalError</c>.
    /// </summary>
    internal async Task<bool> OomKillConfirmedAsync(string id, TimeSpan wait, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(wait);
        try
        {
            while (true)
            {
                await Task.Delay(OomFlagPoll, deadline.Token);
                ContainerInspectResponse state = await docker.Containers.InspectContainerAsync(id, deadline.Token);
                if (state.State?.OOMKilled == true)
                {
                    return true;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static SandboxRunResult MemoryExceeded(int memoryMb) =>
        new(Verdicts.BudgetExceeded, $"Killed: the program exceeded the {memoryMb} MB memory limit.", []);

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

    /// <summary>
    /// Best effort and bounded: whatever goes wrong (already exited, transport error, deadline), the caller keeps its
    /// <c>Timeout</c> verdict and the forced removal in <c>finally</c> still runs.
    /// </summary>
    private async Task KillAsync(string id)
    {
        using var deadline = new CancellationTokenSource(CleanupTimeout);
        try
        {
            await docker.Containers.KillContainerAsync(id, new ContainerKillParameters(), deadline.Token);
        }
#pragma warning disable CA1031 // A failed kill must not turn a Timeout into a retry or an InternalError.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogWarning(exception, "Kill of sandbox {ContainerId} failed; removal follows", id);
        }
    }

    /// <summary>SB-03: always — not tied to the job's or the host's token (a stopping worker still cleans up), but bounded.</summary>
    private async Task RemoveAsync(string id)
    {
        try
        {
            using var deadline = new CancellationTokenSource(CleanupTimeout);
            await docker.Containers.RemoveContainerAsync(id, new ContainerRemoveParameters { Force = true }, deadline.Token);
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
