using System.Text;
using System.Text.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Submissions;
using Web.Api.Messaging;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Submissions.SubmissionTestData;

namespace Web.Api.UnitTests.Messaging;

/// <summary>2.6.1 / MQ-03: ack only after the result is saved; nak (with delay) on failure; terminate what can't be parsed.</summary>
public sealed class GradeResultConsumerTests : BaseHandlerTest
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    private static GradeResultConsumer NewConsumer(IServiceScopeFactory scopeFactory) =>
        new(scopeFactory, Substitute.For<INatsJSContext>(), NullLogger<GradeResultConsumer>.Instance);

    /// <summary>A real recorder over one shared in-memory database, resolved per scope like in the API.</summary>
    private static ServiceProvider Services()
    {
        string database = $"consumer-{Guid.NewGuid()}";
        IDomainEventsDispatcher dispatcher = Substitute.For<IDomainEventsDispatcher>();
        var services = new ServiceCollection();
        services.AddScoped(_ => new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(database)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options,
            dispatcher));
        services.AddSingleton(CreateCache());
        services.AddSingleton(Clock());
        services.AddLogging();
        services.AddScoped<GradeResultRecorder>();
        return services.BuildServiceProvider();
    }

    private static INatsJSMsg<byte[]> Message(byte[] data)
    {
        INatsJSMsg<byte[]> message = Substitute.For<INatsJSMsg<byte[]>>();
        message.Data.Returns(data);
        message.Subject.Returns(Subjects.Graded);
        return message;
    }

    private static byte[] Json(GradeCompleted result) => JsonSerializer.SerializeToUtf8Bytes(result, WireJson);

    private static async Task<Guid> PendingSubmissionAsync(IServiceProvider services)
    {
        using IServiceScope scope = services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var submission = Submission.Create(null, Guid.NewGuid(), 1, SubmissionKind.Run, "code", DateTime.UtcNow);
        db.Submissions.Add(submission);
        await db.SaveChangesAsync();
        return submission.Id;
    }

    [Fact]
    public async Task HandleAsync_Should_AckAfterRecording_When_ResultIsValid()
    {
        using ServiceProvider services = Services();
        using GradeResultConsumer consumer = NewConsumer(services.GetRequiredService<IServiceScopeFactory>());
        Guid id = await PendingSubmissionAsync(services);
        INatsJSMsg<byte[]> message = Message(Json(new GradeCompleted(id, Verdicts.Accepted, null, [], DateTimeOffset.UnixEpoch)));
        SubmissionStatus? statusWhenAcked = null;
#pragma warning disable CA2012 // NSubstitute setup: the ValueTask is configured, not consumed
        message.AckAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            // MQ-03 "ack last": look at the database at the moment of the ack, not afterwards.
            using IServiceScope probe = services.CreateScope();
            statusWhenAcked = probe.ServiceProvider.GetRequiredService<ApplicationDbContext>().Submissions.Single(s => s.Id == id).Status;
            return ValueTask.CompletedTask;
        });
#pragma warning restore CA2012

        await consumer.HandleAsync(message, CancellationToken.None);

        statusWhenAcked.ShouldBe(SubmissionStatus.Graded);
        await message.Received(1).AckAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        await message.DidNotReceiveWithAnyArgs().NakAsync();
        using IServiceScope scope = services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Submissions.SingleAsync(s => s.Id == id))
            .Status.ShouldBe(SubmissionStatus.Graded);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("""{"submissionId":"00000000-0000-0000-0000-000000000000","verdict":"Accepted","tests":[]}""")]
    public async Task HandleAsync_Should_TerminateWithoutAck_When_MessageIsMalformed(string body)
    {
        using GradeResultConsumer consumer = NewConsumer(Services().GetRequiredService<IServiceScopeFactory>());
        INatsJSMsg<byte[]> message = Message(Encoding.UTF8.GetBytes(body));

        await consumer.HandleAsync(message, CancellationToken.None);

        await message.Received(1).AckTerminateAsync(Arg.Any<AckOpts?>(), Arg.Any<CancellationToken>());
        await message.DidNotReceiveWithAnyArgs().AckAsync();
        await message.DidNotReceiveWithAnyArgs().NakAsync();
    }

    [Fact]
    public async Task HandleAsync_Should_NakWithADelayAndNotAck_When_RecordingFails()
    {
        IServiceScopeFactory broken = Substitute.For<IServiceScopeFactory>();
        broken.CreateScope().Returns(_ => throw new InvalidOperationException("database down"));
        using GradeResultConsumer consumer = NewConsumer(broken);
        INatsJSMsg<byte[]> message = Message(Json(new GradeCompleted(Guid.NewGuid(), Verdicts.Accepted, null, [], DateTimeOffset.UnixEpoch)));

        await consumer.HandleAsync(message, CancellationToken.None);

        await message.Received(1).NakAsync(Arg.Is<AckOpts?>(o => o!.Value.NakDelay == TimeSpan.FromSeconds(1)), Arg.Any<CancellationToken>());
        await message.DidNotReceiveWithAnyArgs().AckAsync();
    }

    [Theory]
    [InlineData(1UL, 1)]
    [InlineData(2UL, 2)]
    [InlineData(4UL, 8)]
    [InlineData(10UL, 30)]
    public void RedeliveryDelay_Should_DoubleUpTo30Seconds_When_DeliveriesGrow(ulong numDelivered, int seconds)
    {
        GradeResultConsumer.RedeliveryDelay(numDelivered).ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    public void ConsumerConfig_Should_BeTheDurableExplicitAckConsumer_When_Built()
    {
        ConsumerConfig config = GradeResultConsumer.ConsumerConfig();

        config.DurableName.ShouldBe("api-results");
        config.FilterSubject.ShouldBe("results.graded");
        config.AckPolicy.ShouldBe(ConsumerConfigAckPolicy.Explicit);
        config.MaxDeliver.ShouldBe(GradeResultConsumer.MaxDeliver);
        config.AckWait.ShouldBe(TimeSpan.FromSeconds(30));
    }
}
