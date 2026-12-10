using System.Text.Json;
using CodeBench.Contracts;
using CodeBench.Worker.Common;
using CodeBench.Worker.Messaging;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.ObjectStore;
using NATS.Client.ObjectStore.Models;
using NATS.Net;
using Testcontainers.Nats;

namespace Worker.IntegrationTests.Messaging;

/// <summary>
/// 2.9 end to end: a <c>GradeRequested</c> on <c>jobs.submissions.created</c> → the worker's <c>graders</c> consumer fetches
/// the bundle from the object store, runs the real sandbox, publishes <c>GradeCompleted</c> on <c>results.graded</c> with
/// <c>Msg-Id graded-{id}</c>, and acks (the work-queue job is gone). NATS is a Testcontainer; the topology mirrors the API's.
/// </summary>
#pragma warning disable CA1001 // xunit disposes the NATS client in IAsyncLifetime.DisposeAsync (IAsyncDisposable would clash with it)
public sealed class SubmissionConsumerTests : IAsyncLifetime
#pragma warning restore CA1001
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    private readonly NatsContainer _nats = new NatsBuilder("nats:2").Build();
    private readonly IDockerClient _docker = SandboxEnvironment.Docker();
    private NatsClient _client = null!;
    private INatsJSContext _jetStream = null!;

    public async Task InitializeAsync()
    {
        await SandboxEnvironment.EnsureImageAsync(_docker);
        await _nats.StartAsync();
        _client = new NatsClient(_nats.GetConnectionString());
        _jetStream = _client.CreateJetStreamContext();

        // Same topology the API's JetStreamSetup creates (2.3).
        await _jetStream.CreateOrUpdateStreamAsync(new StreamConfig(Streams.Jobs, [Streams.JobsSubjects]) { Retention = StreamConfigRetention.Workqueue });
        await _jetStream.CreateOrUpdateStreamAsync(new StreamConfig(Streams.Results, [Streams.ResultsSubjects]) { Retention = StreamConfigRetention.Workqueue });
        INatsObjStore bundles = await _client.CreateObjectStoreContext().CreateObjectStoreAsync(new NatsObjConfig(Buckets.ProblemBundles));
        await bundles.PutAsync(Buckets.ProblemBundleKey("sum-of-evens", 1), JsonSerializer.SerializeToUtf8Bytes(SandboxEnvironment.SumOfEvens(), WireJson));
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        await _nats.DisposeAsync();
        _docker.Dispose();
    }

    private static SandboxImages ReadyImages()
    {
        var images = new SandboxImages();
        images.MarkReady();   // EnsureImageAsync verified it in InitializeAsync
        return images;
    }

    [Fact]
    public async Task SubmissionConsumer_Should_GradeAJobAndPublishTheResult_When_AJobArrives()
    {
        using var consumer = new SubmissionConsumer(
            _jetStream,
            new BundleCache(_client.CreateObjectStoreContext()),
            SandboxEnvironment.Runner(_docker),
            ReadyImages(),
            new DateTimeProvider(),
            Microsoft.Extensions.Options.Options.Create(SandboxEnvironment.Options()),
            NullLogger<SubmissionConsumer>.Instance);
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            GradeRequested job = SandboxEnvironment.Job(
                "public class Solution { public long SumOfEvens(int[] nums) { long s = 0; foreach (var n in nums) if ((n & 1) == 0) s += n; return s; } }");
            await _jetStream.PublishAsync(Subjects.SubmissionsCreated, JsonSerializer.SerializeToUtf8Bytes(job, WireJson),
                opts: new NatsJSPubOpts { MsgId = Guid.NewGuid().ToString() });

            // Read the result the way the API's api-results consumer will.
            INatsJSConsumer results = await _jetStream.CreateOrUpdateConsumerAsync(Streams.Results,
                new ConsumerConfig("test-results") { FilterSubject = Subjects.Graded, AckPolicy = ConsumerConfigAckPolicy.Explicit });
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            INatsJSMsg<byte[]>? message = await results.NextAsync<byte[]>(cancellationToken: wait.Token);

            message.ShouldNotBeNull();
            message.Headers!["Nats-Msg-Id"].ToString().ShouldBe($"graded-{job.SubmissionId}");   // MQ-02
            GradeCompleted completed = JsonSerializer.Deserialize<GradeCompleted>(message.Data!, WireJson)!;
            completed.SubmissionId.ShouldBe(job.SubmissionId);
            completed.Verdict.ShouldBe(Verdicts.Accepted);
            completed.Tests.Select(t => t.Name).ShouldBe(["Example", "200k elements"]);
            await message.AckAsync();

            // Acked after publishing: the work-queue job is gone.
            (await _jetStream.GetStreamAsync(Streams.Jobs)).Info.State.Messages.ShouldBe(0L);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }
}
