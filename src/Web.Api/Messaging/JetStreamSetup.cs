using CodeBench.Contracts;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.ObjectStore;

namespace Web.Api.Messaging;

/// <summary>
/// Creates the JetStream topology the grading pipeline needs (2.3, guide 02 §6, guide 09 "Problem bundles"):
/// <list type="bullet">
/// <item><c>JOBS</c> — <c>jobs.&gt;</c>, work-queue, messages expire after 1 h (an unpicked job is stale; the stale-submission sweep fails it).</item>
/// <item><c>RESULTS</c> — <c>results.&gt;</c>, work-queue.</item>
/// <item>object store <c>problem-bundles</c> — versioned bundles <c>{slug}/v{version}</c>.</item>
/// </list>
/// Idempotent: streams use create-or-update, so a restart (or a second API instance) re-applies the same config.
/// Runs in the background and retries with backoff, so a NATS outage at boot never stops the API from starting —
/// <c>/health</c> reports it, and the outbox simply keeps rows until publishing succeeds.
/// </summary>
internal sealed class JetStreamSetup(INatsJSContext jetStream, INatsObjContext objectStore, ILogger<JetStreamSetup> logger)
    : BackgroundService
{
    /// <summary>Jobs older than this are dropped by the server; <c>StaleSubmissionsBackgroundService</c> has failed the submission by then (15 min).</summary>
    internal static readonly TimeSpan JobsMaxAge = TimeSpan.FromHours(1);

    /// <summary>
    /// How long the server remembers a <c>Nats-Msg-Id</c> (MQ-02). Default is 2 min; a publisher that published but
    /// crashed before marking the outbox row processed may resend later than that, so the window is wider.
    /// </summary>
    internal static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);

    internal static StreamConfig JobsStream() => new(Streams.Jobs, [Streams.JobsSubjects])
    {
        Retention = StreamConfigRetention.Workqueue,
        Storage = StreamConfigStorage.File,
        MaxAge = JobsMaxAge,
        DuplicateWindow = DuplicateWindow
    };

    internal static StreamConfig ResultsStream() => new(Streams.Results, [Streams.ResultsSubjects])
    {
        Retention = StreamConfigRetention.Workqueue,
        Storage = StreamConfigStorage.File,
        DuplicateWindow = DuplicateWindow
    };

    internal static NatsObjConfig ProblemBundlesBucket() => new(Buckets.ProblemBundles)
    {
        Description = "Versioned problem bundles {slug}/v{version}: written by the API on publish, read by workers.",
        Storage = NatsObjStorageType.File
    };

    /// <summary>Creates or updates both streams and creates the bucket. Safe to call any number of times.</summary>
    internal static async Task EnsureAsync(INatsJSContext jetStream, INatsObjContext objectStore, CancellationToken cancellationToken)
    {
        await jetStream.CreateOrUpdateStreamAsync(JobsStream(), cancellationToken);
        await jetStream.CreateOrUpdateStreamAsync(ResultsStream(), cancellationToken);
        await objectStore.CreateObjectStoreAsync(ProblemBundlesBucket(), cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (await StartupRetry.RunAsync("JetStream setup", ct => EnsureAsync(jetStream, objectStore, ct), logger, stoppingToken))
        {
            logger.LogInformation(
                "JetStream ready: streams {JobsStream} and {ResultsStream}, bucket {Bucket}",
                Streams.Jobs, Streams.Results, Buckets.ProblemBundles);
        }
    }
}
