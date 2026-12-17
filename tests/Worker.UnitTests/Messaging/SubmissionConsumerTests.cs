using System.Text;
using System.Text.Json;
using CodeBench.Contracts;
using CodeBench.Worker.Common;
using CodeBench.Worker.Messaging;
using CodeBench.Worker.Sandbox;
using Docker.DotNet;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.ObjectStore;

namespace Worker.UnitTests.Messaging;

/// <summary>
/// 2.9.8: the job consumer's contract — durable config, publish-then-ack with <c>Msg-Id graded-{id}</c>, retries via nak,
/// and <c>InternalError</c> on the last delivery so a submission is never left waiting.
/// </summary>
public sealed class SubmissionConsumerTests
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    private static readonly GradeRequested Job = new(Guid.NewGuid(), "sum-of-evens", 1, "algorithms", true, "code", 10, 256);

    private readonly INatsJSContext _jetStream = Substitute.For<INatsJSContext>();
    private readonly INatsObjContext _objects = Substitute.For<INatsObjContext>();
    private readonly SandboxImages _images = new();

    public SubmissionConsumerTests()
    {
        // Every bundle load fails: stands in for "not back-filled yet" / NATS down.
#pragma warning disable CA2012 // NSubstitute setup: the ValueTask is configured, not consumed
        _objects.GetObjectStoreAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<ValueTask<INatsObjStore>>(_ => throw new NatsException("bucket unavailable"));
        _jetStream.PublishAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<INatsSerialize<byte[]>?>(), Arg.Any<NatsJSPubOpts?>(),
                Arg.Any<NatsHeaders?>(), Arg.Any<CancellationToken>())
            .Returns(new ValueTask<PubAckResponse>(new PubAckResponse { Stream = Streams.Results, Seq = 1 }));
#pragma warning restore CA2012
    }

    private SubmissionConsumer Consumer()
    {
        IOptions<SandboxOptions> options = Options.Create(new SandboxOptions());
        var runner = new SandboxRunner(Substitute.For<IDockerClient>(), options, NullLogger<SandboxRunner>.Instance);
        return new SubmissionConsumer(_jetStream, new BundleCache(_objects), runner, _images, new DateTimeProvider(), options,
            NullLogger<SubmissionConsumer>.Instance);
    }

    private static INatsJSMsg<byte[]> Message(byte[] data, ulong delivered)
    {
        INatsJSMsg<byte[]> message = Substitute.For<INatsJSMsg<byte[]>>();
        message.Data.Returns(data);
        message.Subject.Returns(Subjects.SubmissionsCreated);
        message.Metadata.Returns(new NatsJSMsgMetadata(new NatsJSSequencePair(1, 1), delivered, 0, DateTimeOffset.UtcNow, Streams.Jobs, Consumers.Graders, string.Empty));
        return message;
    }

    [Fact]
    public void ConsumerConfig_Should_BeTheDurableGradersConsumer_When_Built()
    {
        ConsumerConfig config = SubmissionConsumer.ConsumerConfig(maxParallel: 4);

        config.DurableName.ShouldBe("graders");
        config.FilterSubjects.ShouldBe(["jobs.runs.created", "jobs.submissions.created"], ignoreOrder: true);
        config.AckPolicy.ShouldBe(ConsumerConfigAckPolicy.Explicit);
        config.MaxDeliver.ShouldBe(3);
        config.MaxAckPending.ShouldBe(4);   // = MaxParallel
        config.AckWait.ShouldBeGreaterThan(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task HandleAsync_Should_NakWithADelayAndPublishNothing_When_AnEarlyDeliveryFails()
    {
        INatsJSMsg<byte[]> message = Message(JsonSerializer.SerializeToUtf8Bytes(Job, WireJson), delivered: 1);

        using SubmissionConsumer consumer = Consumer();
        await consumer.HandleAsync(message, CancellationToken.None);

        await message.Received(1).NakAsync(Arg.Is<AckOpts?>(o => o!.Value.NakDelay == TimeSpan.FromSeconds(5)), Arg.Any<CancellationToken>());
        await message.DidNotReceiveWithAnyArgs().AckAsync();
        await _jetStream.DidNotReceiveWithAnyArgs().PublishAsync<byte[]>(default!, default!);
    }

    [Fact]
    public async Task HandleAsync_Should_PublishInternalErrorThenAck_When_TheLastDeliveryFails()
    {
        INatsJSMsg<byte[]> message = Message(JsonSerializer.SerializeToUtf8Bytes(Job, WireJson), delivered: SubmissionConsumer.MaxDeliver);

        using SubmissionConsumer consumer = Consumer();
        await consumer.HandleAsync(message, CancellationToken.None);

        await _jetStream.Received(1).PublishAsync(
            Subjects.Graded,
            Arg.Is<byte[]>(b => Encoding.UTF8.GetString(b).Contains("\"verdict\":\"InternalError\"", StringComparison.Ordinal)),
            Arg.Any<INatsSerialize<byte[]>?>(),
            Arg.Is<NatsJSPubOpts?>(o => o!.MsgId == $"graded-{Job.SubmissionId}"),
            Arg.Any<NatsHeaders?>(),
            Arg.Any<CancellationToken>());
        await message.Received(1).AckAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        await message.DidNotReceiveWithAnyArgs().NakAsync();
    }

    [Theory]
    [InlineData("x/validate-0123abcd", true)]    // a validation run (3A.4): version 0 + one of the problem's own bundles
    [InlineData("y/validate-0123abcd", false)]   // another problem's bundle
    [InlineData("x/v1/../other", false)]
    [InlineData("x/", false)]
    public async Task HandleAsync_Should_AcceptVersionZeroOnlyWithItsOwnBundleKey_When_Validating(string bundleKey, bool accepted)
    {
        var validation = new GradeRequested(Guid.NewGuid(), "x", 0, "algorithms", true, "reference", 10, 256, bundleKey);
        INatsJSMsg<byte[]> message = Message(JsonSerializer.SerializeToUtf8Bytes(validation, WireJson), delivered: 1);

        using SubmissionConsumer consumer = Consumer();
        await consumer.HandleAsync(message, CancellationToken.None);

        // Accepted: the job goes on to load the bundle (which fails here → nak and retry); rejected: terminated at once.
        if (accepted)
        {
#pragma warning disable CA2012 // NSubstitute verification: the ValueTask is checked, not consumed
            _ = _objects.Received(1).GetObjectStoreAsync(Buckets.ProblemBundles, Arg.Any<CancellationToken>());
#pragma warning restore CA2012
            await message.DidNotReceiveWithAnyArgs().AckTerminateAsync();
        }
        else
        {
            await message.Received(1).AckTerminateAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"submissionId":"00000000-0000-0000-0000-000000000000","problemSlug":"x","problemVersion":1,"graderKind":"algorithms","includeHidden":true,"code":"c","timeoutSeconds":10,"memoryMb":256}""")]
    [InlineData("""{"submissionId":"7d0f9f3a-0000-0000-0000-000000000001","problemSlug":"x","problemVersion":0,"graderKind":"algorithms","includeHidden":true,"code":"c","timeoutSeconds":10,"memoryMb":256}""")]
    public async Task HandleAsync_Should_TerminateAMalformedJob_When_ItCannotBeGraded(string body)
    {
        INatsJSMsg<byte[]> message = Message(Encoding.UTF8.GetBytes(body), delivered: 1);

        using SubmissionConsumer consumer = Consumer();
        await consumer.HandleAsync(message, CancellationToken.None);

        await message.Received(1).AckTerminateAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        await message.DidNotReceiveWithAnyArgs().AckAsync();
    }

    [Theory]
    [InlineData(1UL, 5)]
    [InlineData(2UL, 10)]
    public void RetryDelay_Should_GrowWithDeliveries_When_Retrying(ulong delivered, int seconds)
    {
        SubmissionConsumer.RetryDelay(delivered).ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    public async Task ExecuteAsync_Should_TakeNoJobs_When_SandboxImagesAreNotReadyYet()
    {
        using SubmissionConsumer consumer = Consumer();
        await consumer.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(300);
            await _jetStream.DidNotReceiveWithAnyArgs().CreateOrUpdateConsumerAsync(default!, default!, default);

            _images.MarkReady();

            for (int i = 0; i < 30 && _jetStream.ReceivedCalls().All(c => c.GetMethodInfo().Name != nameof(INatsJSContext.CreateOrUpdateConsumerAsync)); i++)
            {
                await Task.Delay(100);
            }

            await _jetStream.ReceivedWithAnyArgs().CreateOrUpdateConsumerAsync(default!, default!, default);
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task HandleAsync_Should_RetryPublishingTheSameResultAndAckOnce_When_PublishingFailsTransiently()
    {
#pragma warning disable CA2012 // NSubstitute setup: the ValueTask is configured, not consumed
        _jetStream.PublishAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<INatsSerialize<byte[]>?>(), Arg.Any<NatsJSPubOpts?>(),
                Arg.Any<NatsHeaders?>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => throw new NatsException("no responders"),
                _ => throw new NatsException("no responders"),
                _ => new ValueTask<PubAckResponse>(new PubAckResponse { Stream = Streams.Results, Seq = 7 }));
#pragma warning restore CA2012
        INatsJSMsg<byte[]> message = Message(JsonSerializer.SerializeToUtf8Bytes(Job, WireJson), delivered: SubmissionConsumer.MaxDeliver);
        using SubmissionConsumer consumer = Consumer();

        await consumer.HandleAsync(message, CancellationToken.None);

        await _jetStream.ReceivedWithAnyArgs(3).PublishAsync<byte[]>(default!, default!);
        await message.Received(2).AckProgressAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());   // lease kept alive
        await message.Received(1).AckAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        await message.DidNotReceiveWithAnyArgs().NakAsync();
    }
}
