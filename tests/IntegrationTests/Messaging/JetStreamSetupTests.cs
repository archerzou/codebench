using System.Diagnostics;
using CodeBench.Contracts;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.ObjectStore;
using NATS.Net;
using Web.Api.Messaging;

namespace IntegrationTests.Messaging;

/// <summary>
/// 2.3 against a real NATS server (Testcontainers): the hosted <see cref="JetStreamSetup"/> creates both streams and
/// the bundle bucket on start-up, re-running it is harmless, and the stream drops a re-published <c>Msg-Id</c> (MQ-02).
/// </summary>
public sealed class JetStreamSetupTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private INatsJSContext JetStream => Factory.Services.GetRequiredService<INatsJSContext>();

    private INatsObjContext ObjectStore => Factory.Services.GetRequiredService<INatsObjContext>();

    /// <summary>The hosted service runs in the background; give it a moment on a cold container.</summary>
    private async Task<INatsJSStream> StreamWhenReadyAsync(string name)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return await JetStream.GetStreamAsync(name);
            }
            catch (NatsJSApiException) when (clock.Elapsed < TimeSpan.FromSeconds(15))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200));
            }
        }
    }

    [Fact]
    public async Task JetStreamSetup_Should_CreateBothWorkQueueStreams_When_TheApiStarts()
    {
        INatsJSStream jobs = await StreamWhenReadyAsync(Streams.Jobs);
        INatsJSStream results = await StreamWhenReadyAsync(Streams.Results);

        jobs.Info.Config.Subjects.ShouldBe([Streams.JobsSubjects]);
        jobs.Info.Config.Retention.ShouldBe(StreamConfigRetention.Workqueue);
        jobs.Info.Config.MaxAge.ShouldBe(TimeSpan.FromHours(1));
        jobs.Info.Config.DuplicateWindow.ShouldBe(TimeSpan.FromMinutes(10));
        results.Info.Config.Subjects.ShouldBe([Streams.ResultsSubjects]);
        results.Info.Config.Retention.ShouldBe(StreamConfigRetention.Workqueue);
    }

    [Fact]
    public async Task JetStreamSetup_Should_CreateTheProblemBundlesBucket_When_TheApiStarts()
    {
        await StreamWhenReadyAsync(Streams.Results);   // the bucket is created right after the streams

        INatsObjStore bucket = await ObjectStore.GetObjectStoreAsync(Buckets.ProblemBundles);

        bucket.Bucket.ShouldBe(Buckets.ProblemBundles);
    }

    [Fact]
    public async Task EnsureAsync_Should_BeIdempotent_When_RunAgain()
    {
        await StreamWhenReadyAsync(Streams.Results);

        // A restart or a second API instance re-applies the same topology.
        await JetStreamSetup.EnsureAsync(JetStream, ObjectStore, CancellationToken.None);
        await JetStreamSetup.EnsureAsync(JetStream, ObjectStore, CancellationToken.None);

        (await JetStream.GetStreamAsync(Streams.Jobs)).Info.Config.Retention.ShouldBe(StreamConfigRetention.Workqueue);
        (await ObjectStore.GetObjectStoreAsync(Buckets.ProblemBundles)).Bucket.ShouldBe(Buckets.ProblemBundles);
    }

    [Fact]
    public async Task JobsStream_Should_DropTheSecondPublish_When_MsgIdRepeats()
    {
        INatsJSStream jobs = await StreamWhenReadyAsync(Streams.Jobs);
        string subject = $"jobs.test.{Guid.NewGuid():N}";   // own subject: no grading consumer ever sees it
        var opts = new NatsJSPubOpts { MsgId = Guid.NewGuid().ToString() };

        PubAckResponse first = await JetStream.PublishAsync(subject, "payload"u8.ToArray(), opts: opts);
        PubAckResponse second = await JetStream.PublishAsync(subject, "payload"u8.ToArray(), opts: opts);

        first.Stream.ShouldBe(Streams.Jobs);
        first.Duplicate.ShouldBeFalse();
        second.Duplicate.ShouldBeTrue();   // the outbox may resend after a crash; the job is still queued once
        await jobs.PurgeAsync(new StreamPurgeRequest { Filter = subject });
    }
}
