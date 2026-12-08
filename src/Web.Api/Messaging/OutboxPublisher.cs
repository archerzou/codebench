using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Web.Api.Common;
using Web.Api.Database;

namespace Web.Api.Messaging;

/// <summary>
/// Publishes outbox rows to JetStream (2.5, guide 02 §7, ADR 0003). Every 500 ms, in <b>one transaction</b>: claim up to
/// <see cref="BatchSize"/> unprocessed rows oldest-first with <c>FOR UPDATE SKIP LOCKED</c> (two API instances never
/// publish the same row — MQ-04), publish each with <c>Msg-Id = outbox id</c> (JetStream drops a re-publish within the
/// duplicate window — MQ-02), then stamp <c>ProcessedAt</c> from <see cref="IDateTimeProvider"/> or store the error on
/// the row, and commit.
/// <list type="bullet">
/// <item>A failing row doesn't block the others: its error is recorded and the batch moves on. A row the broker rejects
/// while connected backs off (<see cref="OutboxMessage.RetryDelay"/>, up to 5 min) and later rows are claimed meanwhile;
/// a failure while disconnected is an outage — no penalty, the batch stops. After
/// <see cref="MaxConsecutiveFailures"/> failures in a row NATS itself is down, so the batch stops early and the loop
/// backs off (up to 30 s) instead of hammering it — every publish is time-boxed, so row locks are held briefly.</item>
/// <item>A full batch is followed by the next one immediately, so a burst drains without waiting for ticks.</item>
/// </list>
/// </summary>
internal sealed class OutboxPublisher(
    IServiceScopeFactory scopeFactory,
    INatsJSContext jetStream,
    IDateTimeProvider clock,
    IOptions<OutboxOptions> options,
    ILogger<OutboxPublisher> logger)
    : BackgroundService
{
    internal const int BatchSize = 50;
    internal const int MaxConsecutiveFailures = 3;

    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    internal static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>What one batch did; <c>Published + Failed</c> is the number of rows it claimed and handled.</summary>
    internal sealed record BatchResult(int Published, int Failed);

    /// <summary>Claims, publishes and stamps one batch inside a single transaction.</summary>
    internal async Task<BatchResult> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Served by the partial index ix_outbox_messages_unprocessed (occurred_at) WHERE processed_at IS NULL. Rows the
        // broker rejected wait for their next_attempt_at, so they can't keep the oldest-first claim to themselves.
        DateTime now = clock.UtcNow;
        List<OutboxMessage> batch = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE processed_at IS NULL
                  AND (next_attempt_at IS NULL OR next_attempt_at <= {now})
                ORDER BY occurred_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        int published = 0, failed = 0, consecutiveFailures = 0;
        foreach (OutboxMessage message in batch)
        {
            if (consecutiveFailures >= MaxConsecutiveFailures)
            {
                break;   // NATS is down: leave the rest unclaimed (released at commit) for a later batch
            }

            string? error = await TryPublishAsync(message, cancellationToken);
            if (error is null)
            {
                message.MarkProcessed(clock.UtcNow);
                published++;
                consecutiveFailures = 0;
            }
            else if (IsBrokerReachable())
            {
                message.RecordRejection(error, clock.UtcNow);   // this row's problem: back off, let the rows behind it go
                failed++;
                consecutiveFailures++;
            }
            else
            {
                message.RecordFailure(error);                   // outage: retry next batch, no penalty
                failed++;
                consecutiveFailures = MaxConsecutiveFailures;   // and stop this batch now
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new BatchResult(published, failed);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("Outbox publisher disabled ({Setting} = false)", $"{OutboxOptions.SectionName}:Enabled");
            return;
        }

        TimeSpan delay = PollInterval;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                BatchResult result = await PublishBatchAsync(stoppingToken);

                delay = NextDelay(result, delay);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Database hiccup: log and keep polling; the rows stay in the outbox.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogError(exception, "Outbox batch failed; retrying in {RetryDelay}", MaxBackoff);
                delay = MaxBackoff;
            }

            if (delay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// The wait before the next batch: none after a full batch (drain a burst), the poll interval normally, and a
    /// doubling backoff up to 30 s while rows are waiting but nothing gets through (NATS down).
    /// </summary>
    internal static TimeSpan NextDelay(BatchResult result, TimeSpan previous)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result is { Published: 0, Failed: > 0 })
        {
            long doubled = Math.Max(previous.Ticks, PollInterval.Ticks) * 2;
            return TimeSpan.FromTicks(Math.Min(doubled, MaxBackoff.Ticks));
        }

        return result.Published + result.Failed >= BatchSize ? TimeSpan.Zero : PollInterval;
    }

    /// <summary>Connected right now? A failure while connected is the row's (or the server's); otherwise it's an outage.</summary>
    private bool IsBrokerReachable() => jetStream.Connection.ConnectionState == NatsConnectionState.Open;

    /// <summary>Publishes one row; returns null on success (a duplicate ack counts: it's already in the stream), else the error.</summary>
    private async Task<string?> TryPublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(PublishTimeout);

        try
        {
            PubAckResponse ack = await jetStream.PublishAsync(
                message.Type,
                Encoding.UTF8.GetBytes(message.Payload),
                opts: new NatsJSPubOpts { MsgId = message.Id.ToString() },
                cancellationToken: timeout.Token);
            ack.EnsureSuccess();

            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Any publish failure (timeout, no stream for the subject, NATS down) is stored on the row and retried.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogWarning(exception, "Outbox publish failed for {MessageId} ({Subject})", message.Id, message.Type);
            return exception is OperationCanceledException ? $"Publish timed out after {PublishTimeout.TotalSeconds:F0} s" : exception.Message;
        }
    }
}
