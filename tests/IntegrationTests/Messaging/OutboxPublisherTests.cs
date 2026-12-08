using System.Diagnostics;
using System.Text.Json.Nodes;
using CodeBench.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Web.Api;
using Web.Api.Database;
using Web.Api.Messaging;

namespace IntegrationTests.Messaging;

/// <summary>
/// 2.5 against real Postgres + NATS: rows publish with <c>Msg-Id = outbox id</c> and get <c>ProcessedAt</c>; a failing
/// row keeps its error and doesn't block the batch; a row another transaction holds is skipped, not waited for
/// (<c>FOR UPDATE SKIP LOCKED</c>); and the background loop publishes on its own. The shared host has the loop off
/// (<c>Outbox:Enabled=false</c>), so each test drives <see cref="OutboxPublisher.PublishBatchAsync"/> deterministically.
/// </summary>
public sealed class OutboxPublisherTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    /// <summary>Earlier than any real row, so these rows are first in the oldest-first batch.</summary>
    private static readonly DateTime LongAgo = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private OutboxPublisher Publisher => Factory.Services.GetRequiredService<OutboxPublisher>();

    private INatsJSContext JetStream => Factory.Services.GetRequiredService<INatsJSContext>();

    /// <summary>A test-only subject inside <c>jobs.&gt;</c>: lands in JOBS, but no grading consumer filters on it.</summary>
    private static string TestSubject() => $"jobs.test.{Guid.NewGuid():N}";

    private async Task<OutboxMessage> InsertAsync(string subject, DateTime occurredAt)
    {
        var message = OutboxMessage.Create(subject, new { probe = Guid.NewGuid() }, occurredAt);
        await WithDbAsync(db =>
        {
            db.OutboxMessages.Add(message);
            return db.SaveChangesAsync();
        });
        return message;
    }

    private Task<OutboxMessage> ReloadAsync(Guid id) =>
        WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == id));

    /// <summary>Takes the one message on <paramref name="subject"/> off JOBS (work-queue: ack removes it).</summary>
    private async Task<INatsJSMsg<byte[]>> TakeAsync(string subject)
    {
        INatsJSConsumer consumer = await JetStream.CreateOrUpdateConsumerAsync(Streams.Jobs, new ConsumerConfig
        {
            Name = $"test-{Guid.NewGuid():N}",
            FilterSubject = subject,
            AckPolicy = ConsumerConfigAckPolicy.Explicit
        });
        try
        {
            INatsJSMsg<byte[]>? message = await consumer.NextAsync<byte[]>();
            message.ShouldNotBeNull();
            await message.AckAsync();
            return message;
        }
        finally
        {
            await JetStream.DeleteConsumerAsync(Streams.Jobs, consumer.Info.Name);
        }
    }

    [Fact]
    public async Task PublishBatchAsync_Should_PublishWithTheOutboxIdAsMsgIdAndStampProcessedAt_When_RowIsPending()
    {
        string subject = TestSubject();
        OutboxMessage row = await InsertAsync(subject, LongAgo);

        OutboxPublisher.BatchResult result = await Publisher.PublishBatchAsync(CancellationToken.None);

        result.Published.ShouldBeGreaterThanOrEqualTo(1);
        OutboxMessage stored = await ReloadAsync(row.Id);
        stored.ProcessedAt.ShouldNotBeNull();
        stored.Error.ShouldBeNull();

        INatsJSMsg<byte[]> published = await TakeAsync(subject);
        published.Headers!["Nats-Msg-Id"].ToString().ShouldBe(row.Id.ToString());   // MQ-02
        // Same JSON, not the same bytes: jsonb stores a canonical form (whitespace, key order), so compare parsed.
        JsonNode.DeepEquals(JsonNode.Parse(published.Data!), JsonNode.Parse(row.Payload)).ShouldBeTrue();
    }

    [Fact]
    public async Task PublishBatchAsync_Should_StoreTheErrorAndCarryOn_When_ARowCannotBePublished()
    {
        OutboxMessage unroutable = await InsertAsync($"unrouted.test.{Guid.NewGuid():N}", LongAgo);   // no stream captures it
        string subject = TestSubject();
        OutboxMessage next = await InsertAsync(subject, LongAgo.AddSeconds(1));
        try
        {
            OutboxPublisher.BatchResult result = await Publisher.PublishBatchAsync(CancellationToken.None);

            result.Failed.ShouldBeGreaterThanOrEqualTo(1);
            OutboxMessage failed = await ReloadAsync(unroutable.Id);
            failed.ProcessedAt.ShouldBeNull();                 // stays for a retry
            failed.Error.ShouldNotBeNullOrWhiteSpace();         // MQ-04: stored, not swallowed
            (await ReloadAsync(next.Id)).ProcessedAt.ShouldNotBeNull();   // the batch carried on
            await TakeAsync(subject);
        }
        finally
        {
            await WithDbAsync(db => db.OutboxMessages.Where(m => m.Id == unroutable.Id).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task PublishBatchAsync_Should_SkipARowAnotherTransactionHolds_When_Claiming()
    {
        string subject = TestSubject();
        OutboxMessage row = await InsertAsync(subject, LongAgo);

        // Another publisher (instance) has claimed the row and not committed yet.
        using IServiceScope scope = Factory.Services.CreateScope();
        ApplicationDbContext other = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using (IDbContextTransaction claim = await other.Database.BeginTransactionAsync())
        {
            await other.Database.ExecuteSqlAsync($"SELECT id FROM outbox_messages WHERE id = {row.Id} FOR UPDATE");

            var clock = Stopwatch.StartNew();
            await Publisher.PublishBatchAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

            clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));             // skipped, not waited for
            (await ReloadAsync(row.Id)).ProcessedAt.ShouldBeNull();              // and not published twice
            await claim.RollbackAsync();
        }

        await Publisher.PublishBatchAsync(CancellationToken.None);

        (await ReloadAsync(row.Id)).ProcessedAt.ShouldNotBeNull();
        await TakeAsync(subject);
    }

    [Fact]
    public async Task OutboxPublisher_Should_PublishInTheBackground_When_Enabled()
    {
        using WebApplicationFactory<Program> enabled = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Outbox:Enabled", "true"));
        using HttpClient client = enabled.CreateClient();   // starts the host and its hosted services
        string subject = TestSubject();
        OutboxMessage row = await InsertAsync(subject, LongAgo);

        var clock = Stopwatch.StartNew();
        while ((await ReloadAsync(row.Id)).ProcessedAt is null && clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        (await ReloadAsync(row.Id)).ProcessedAt.ShouldNotBeNull();
        await TakeAsync(subject);
    }

    [Fact]
    public async Task PublishBatchAsync_Should_DeferARejectedRow_When_TheBrokerIsReachable()
    {
        OutboxMessage unroutable = await InsertAsync($"unrouted.test.{Guid.NewGuid():N}", LongAgo);
        try
        {
            await Publisher.PublishBatchAsync(CancellationToken.None);

            OutboxMessage stored = await ReloadAsync(unroutable.Id);
            stored.Attempts.ShouldBe(1);
            stored.NextAttemptAt.ShouldNotBeNull();
            stored.NextAttemptAt.Value.ShouldBeGreaterThan(DateTime.UtcNow);   // not claimable again yet
            stored.ProcessedAt.ShouldBeNull();                                  // still retryable

            await Publisher.PublishBatchAsync(CancellationToken.None);
            (await ReloadAsync(unroutable.Id)).Attempts.ShouldBe(1);           // skipped while backing off
        }
        finally
        {
            await WithDbAsync(db => db.OutboxMessages.Where(m => m.Id == unroutable.Id).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task PublishBatchAsync_Should_ReachRowsBehindFailingOnes_When_TheHeadKeepsFailing()
    {
        // More failing rows at the head than the consecutive-failure cutoff (3): the first batch stops at them.
        List<OutboxMessage> failing = [];
        for (int i = 0; i < OutboxPublisher.MaxConsecutiveFailures + 1; i++)
        {
            failing.Add(await InsertAsync($"unrouted.test.{Guid.NewGuid():N}", LongAgo.AddSeconds(i)));
        }

        string subject = TestSubject();
        OutboxMessage behind = await InsertAsync(subject, LongAgo.AddMinutes(1));
        try
        {
            await Publisher.PublishBatchAsync(CancellationToken.None);   // 3 rejected → backed off, batch stopped
            await Publisher.PublishBatchAsync(CancellationToken.None);   // the 3 are skipped: the 4th fails, the good row goes

            (await ReloadAsync(behind.Id)).ProcessedAt.ShouldNotBeNull();   // MQ-04: a failing row never blocks the ones behind
            await TakeAsync(subject);
        }
        finally
        {
            Guid[] ids = [.. failing.Select(m => m.Id)];
            await WithDbAsync(db => db.OutboxMessages.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync());
        }
    }
}
