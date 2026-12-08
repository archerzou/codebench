using System.Text.Json;
using CodeBench.Contracts;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;

namespace Web.Api.Messaging;

/// <summary>
/// Pulls <see cref="GradeCompleted"/> results from the durable consumer <c>api-results</c> on <c>RESULTS</c> (2.6, guide 02
/// §7) — API instances compete for messages, each result is handled once. Per message: deserialize → record in a fresh
/// scope (<see cref="GradeResultRecorder"/>) → <b>then</b> ack (MQ-03). A failure naks with a delay, so the result is
/// redelivered up to <see cref="MaxDeliver"/> times; a malformed message is terminated at once (retrying can't fix it).
/// Creating the consumer and losing the connection are retried with backoff (<see cref="StartupRetry"/>), never crash
/// the host.
/// </summary>
internal sealed class GradeResultConsumer(
    IServiceScopeFactory scopeFactory,
    INatsJSContext jetStream,
    ILogger<GradeResultConsumer> logger)
    : BackgroundService
{
    internal const int MaxDeliver = 5;

    /// <summary>Recording a result is a few rows; a message un-acked for this long is redelivered.</summary>
    internal static readonly TimeSpan AckWait = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    internal static ConsumerConfig ConsumerConfig() => new(Consumers.ApiResults)
    {
        DurableName = Consumers.ApiResults,
        FilterSubject = Subjects.Graded,
        AckPolicy = ConsumerConfigAckPolicy.Explicit,
        AckWait = AckWait,
        MaxDeliver = MaxDeliver
    };

    /// <summary>Retry delay after a failed attempt: 1 s, 2 s, 4 s, … (capped at 30 s) by delivery count.</summary>
    internal static TimeSpan RedeliveryDelay(ulong numDelivered) =>
        TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Max(0, (double)numDelivered - 1))));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Outer loop: (re)create the consumer and consume until the connection drops; then start over with backoff.
        while (!stoppingToken.IsCancellationRequested)
        {
            INatsJSConsumer? consumer = null;
            bool ready = await StartupRetry.RunAsync(
                "Results consumer setup",
                async ct => consumer = await jetStream.CreateOrUpdateConsumerAsync(Streams.Results, ConsumerConfig(), ct),
                logger,
                stoppingToken);
            if (!ready || consumer is null)
            {
                return;
            }

            logger.LogInformation("Consuming {Subject} as {Consumer}", Subjects.Graded, Consumers.ApiResults);
            try
            {
                await foreach (INatsJSMsg<byte[]> message in consumer.ConsumeAsync<byte[]>(cancellationToken: stoppingToken))
                {
                    await HandleAsync(message, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Connection lost / consumer deleted: set it up again; un-acked messages are redelivered.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogWarning(exception, "Results consumer stopped; restarting");
            }
        }
    }

    /// <summary>Handles one message; acks only after the result is saved.</summary>
    internal async Task HandleAsync(INatsJSMsg<byte[]> message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        GradeCompleted? result = Deserialize(message.Data);
        if (result is null)
        {
            logger.LogError("Malformed grade result on {Subject} terminated (not redelivered)", message.Subject);
            await message.AckTerminateAsync(cancellationToken: cancellationToken);
            return;
        }

        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            GradeResultRecorder.Outcome outcome = await scope.ServiceProvider.GetRequiredService<GradeResultRecorder>()
                .RecordAsync(result, cancellationToken);

            await message.AckAsync(cancellationToken: cancellationToken);
            logger.LogInformation("Grade result for {SubmissionId}: {Outcome} ({Verdict})", result.SubmissionId, outcome, result.Verdict);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;   // shutting down: no ack, the server redelivers after AckWait
        }
#pragma warning disable CA1031 // Database hiccup, a lost race on the progress row, …: nak and let JetStream redeliver.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ulong delivered = message.Metadata?.NumDelivered ?? 1;
            if (delivered >= MaxDeliver)
            {
                // MQ-03: poison — the server stops here; StaleSubmissionsBackgroundService fails the submission after 15 min.
                logger.LogError(exception, "Grade result for {SubmissionId} failed {Attempts} times; giving up", result.SubmissionId, delivered);
            }
            else
            {
                logger.LogWarning(exception, "Grade result for {SubmissionId} failed (attempt {Attempt}); redelivering", result.SubmissionId, delivered);
            }

            await message.NakAsync(new AckOpts { NakDelay = RedeliveryDelay(delivered) }, cancellationToken);
        }
    }

    private static GradeCompleted? Deserialize(byte[]? data)
    {
        if (data is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            GradeCompleted? result = JsonSerializer.Deserialize<GradeCompleted>(data, WireJson);
            return result is { SubmissionId: var id } && id != Guid.Empty ? result : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
