using System.Text.Json;
using CodeBench.Contracts;
using CodeBench.Worker.Common;
using CodeBench.Worker.Sandbox;
using Microsoft.Extensions.Options;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;

namespace CodeBench.Worker.Messaging;

/// <summary>
/// The worker's job loop (2.9.8, guide 03): durable consumer <c>graders</c> on <c>JOBS</c> (Runs and Submits), up to
/// <see cref="SandboxOptions.MaxParallel"/> sandboxes at once (= <c>MaxAckPending</c>). Per job: bundle → sandbox →
/// publish <see cref="GradeCompleted"/> with <c>Msg-Id graded-{submissionId}</c> (MQ-02) → <b>then</b> ack (MQ-03).
/// <list type="bullet">
/// <item>Infrastructure failure (daemon down, bundle not there yet): nak with a delay; on the last of
/// <see cref="MaxDeliver"/> deliveries publish <c>InternalError</c> instead, so the submission is never left Pending.</item>
/// <item>Publishing the result is retried with the same result and <c>Msg-Id</c> while the job's lease is kept alive; the
/// job is acked only after JetStream accepted the result.</item>
/// <item>No job is taken before every sandbox image is present (<see cref="SandboxImages"/>).</item>
/// <item>A malformed job is terminated (no retry can fix it). A worker stopping mid-job doesn't ack: JetStream redelivers.</item>
/// </list>
/// </summary>
internal sealed class SubmissionConsumer(
    INatsJSContext jetStream,
    BundleCache bundles,
    SandboxRunner sandbox,
    SandboxImages images,
    IDateTimeProvider clock,
    IOptions<SandboxOptions> options,
    ILogger<SubmissionConsumer> logger)
    : BackgroundService
{
    internal const int MaxDeliver = 3;

    /// <summary>Longer than any sandbox run (timeout + start-up), so a healthy job is never redelivered mid-run.</summary>
    internal static readonly TimeSpan AckWait = TimeSpan.FromMinutes(2);

    /// <summary>Waits between attempts to publish a computed result (lease kept alive with AckProgress meanwhile).</summary>
    internal static readonly TimeSpan[] PublishRetryDelays =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    internal static ConsumerConfig ConsumerConfig(int maxParallel) => new(Consumers.Graders)
    {
        DurableName = Consumers.Graders,
        FilterSubjects = [Subjects.RunsCreated, Subjects.SubmissionsCreated],
        AckPolicy = ConsumerConfigAckPolicy.Explicit,
        AckWait = AckWait,
        MaxDeliver = MaxDeliver,
        MaxAckPending = maxParallel
    };

    /// <summary>Retry delay after a failed delivery: 5 s, 10 s, … — time for the daemon or the bundle back-fill to recover.</summary>
    internal static TimeSpan RetryDelay(ulong delivered) => TimeSpan.FromSeconds(5 * Math.Max(1, (double)delivered));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // No job is taken before every sandbox image is on the daemon (a fresh daemon may still be pulling).
        try
        {
            await images.WaitUntilReadyAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        int maxParallel = Math.Max(1, options.Value.MaxParallel);
        using var slots = new SemaphoreSlim(maxParallel);
        var running = new List<Task>();

        while (!stoppingToken.IsCancellationRequested)
        {
            INatsJSConsumer? consumer = null;
            if (!await StartupRetry.RunAsync(
                    "Job consumer setup",
                    async ct => consumer = await jetStream.CreateOrUpdateConsumerAsync(Streams.Jobs, ConsumerConfig(maxParallel), ct),
                    logger,
                    stoppingToken) || consumer is null)
            {
                break;
            }

            logger.LogInformation("Consuming {Stream} as {Consumer}, {MaxParallel} at a time", Streams.Jobs, Consumers.Graders, maxParallel);
            try
            {
                await foreach (INatsJSMsg<byte[]> message in consumer.ConsumeAsync<byte[]>(cancellationToken: stoppingToken))
                {
                    await slots.WaitAsync(stoppingToken);
                    running.RemoveAll(t => t.IsCompleted);
                    running.Add(Task.Run(async () =>
                    {
                        try
                        {
                            await HandleAsync(message, stoppingToken);
                        }
                        finally
                        {
                            slots.Release();
                        }
                    }, CancellationToken.None));
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
#pragma warning disable CA1031 // Connection lost / consumer deleted: set up again; un-acked jobs are redelivered.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogWarning(exception, "Job consumer stopped; restarting");
            }
        }

        await Task.WhenAll(running);   // let in-flight sandboxes finish or be cleaned up
    }

    /// <summary>One job: grade, publish, then ack — or nak / terminate as described on the type.</summary>
    internal async Task HandleAsync(INatsJSMsg<byte[]> message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        GradeRequested? job = Deserialize(message.Data);
        if (job is null)
        {
            logger.LogError("Malformed job on {Subject} terminated", message.Subject);
            await message.AckTerminateAsync(cancellationToken: cancellationToken);
            return;
        }

        SandboxRunResult result;
        try
        {
            // A validation (3A.4) names its draft bundle; everything else grades the published version.
            ProblemBundle bundle = await bundles.GetAsync(
                job.BundleKey ?? Buckets.ProblemBundleKey(job.ProblemSlug, job.ProblemVersion), cancellationToken);
            result = await sandbox.RunAsync(job, bundle, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;   // shutting down: no ack, JetStream redelivers to another worker
        }
#pragma warning disable CA1031 // Daemon/NATS/bundle failures: retried via nak; the last attempt reports InternalError.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ulong delivered = message.Metadata?.NumDelivered ?? 1;
            if (delivered < MaxDeliver)
            {
                logger.LogWarning(exception, "Job {SubmissionId} failed (delivery {Delivered}/{MaxDeliver}); retrying", job.SubmissionId, delivered, MaxDeliver);
                await message.NakAsync(new AckOpts { NakDelay = RetryDelay(delivered) }, cancellationToken);
                return;
            }

            logger.LogError(exception, "Job {SubmissionId} failed {Delivered} times; reporting InternalError", job.SubmissionId, delivered);
            result = new SandboxRunResult(Verdicts.InternalError, null, []);
        }

        var completed = new GradeCompleted(
            job.SubmissionId, result.Verdict, result.CompilerOutput, result.Tests, new DateTimeOffset(clock.UtcNow, TimeSpan.Zero));
        try
        {
            await PublishAsync(completed, message, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;   // no ack: redelivered
        }
#pragma warning disable CA1031 // Publishing kept failing: retry the job if JetStream still will, else the sweep is the last resort.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ulong delivered = message.Metadata?.NumDelivered ?? 1;
            if (delivered < MaxDeliver)
            {
                logger.LogWarning(exception, "Result for {SubmissionId} could not be published; redelivering the job", job.SubmissionId);
                await message.NakAsync(new AckOpts { NakDelay = RetryDelay(delivered) }, cancellationToken);
            }
            else
            {
                logger.LogError(exception,
                    "Result for {SubmissionId} ({Verdict}) could not be published on the last delivery; the stale-submission sweep will fail it",
                    job.SubmissionId, result.Verdict);
            }

            return;
        }

        await message.AckAsync(cancellationToken: cancellationToken);   // MQ-03: only after the result is accepted
        logger.LogInformation("Job {SubmissionId} graded: {Verdict}", job.SubmissionId, result.Verdict);
    }

    /// <summary>
    /// Publishes the computed result, retrying the <b>same</b> message (same <c>Msg-Id</c>, so a retry after a lost ack is a
    /// no-op) while telling JetStream the job is still in progress, so its lease doesn't expire and hand it to another worker.
    /// </summary>
    private async Task PublishAsync(GradeCompleted completed, INatsJSMsg<byte[]> message, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(completed, WireJson);
        var opts = new NatsJSPubOpts { MsgId = $"graded-{completed.SubmissionId}" };

        for (int attempt = 0; attempt <= PublishRetryDelays.Length; attempt++)
        {
            try
            {
                PubAckResponse ack = await jetStream.PublishAsync(Subjects.Graded, payload, opts: opts, cancellationToken: cancellationToken);
                ack.EnsureSuccess();
                return;
            }
            catch (Exception exception) when (attempt < PublishRetryDelays.Length && exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Publishing the result for {SubmissionId} failed (attempt {Attempt}); retrying",
                    completed.SubmissionId, attempt + 1);
                await message.AckProgressAsync(cancellationToken: cancellationToken);
                await Task.Delay(PublishRetryDelays[attempt], cancellationToken);
            }
        }
    }

    private static GradeRequested? Deserialize(byte[]? data)
    {
        if (data is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            GradeRequested? job = JsonSerializer.Deserialize<GradeRequested>(data, WireJson);
            if (job is not { SubmissionId: var id, ProblemSlug: { Length: > 0 } slug, GraderKind: { Length: > 0 }, Code: not null }
                || id == Guid.Empty || job.TimeoutSeconds <= 0 || job.MemoryMb <= 0)
            {
                return null;
            }

            // A published version is ≥ 1; a validation (3A.4, version 0) must name one of this problem's own bundles.
            bool bundleOk = job.BundleKey is null
                ? job.ProblemVersion >= 1
                : job.ProblemVersion >= 0 && Buckets.IsBundleKeyOf(slug, job.BundleKey);
            return bundleOk ? job : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
