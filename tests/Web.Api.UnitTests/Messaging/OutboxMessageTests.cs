using System.Text.Json;
using CodeBench.Contracts;
using Web.Api.Messaging;

namespace Web.Api.UnitTests.Messaging;

/// <summary>2.1.3: the outbox row carries the subject and the camelCase JSON the worker reads (MQ-01).</summary>
public sealed class OutboxMessageTests
{
    private static readonly DateTime At = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions WorkerJson = new(JsonSerializerDefaults.Web);

    private static GradeRequested Request(Guid submissionId) =>
        new(submissionId, "sum-of-evens", 1, "algorithms", IncludeHidden: true, "public class Solution { }", TimeoutSeconds: 10, MemoryMb: 256);

    [Fact]
    public void Create_Should_SerializeThePayloadAsCamelCaseJson_When_Created()
    {
        var submissionId = Guid.NewGuid();

        var message = OutboxMessage.Create(Subjects.SubmissionsCreated, Request(submissionId), At);

        message.Type.ShouldBe("jobs.submissions.created");
        message.OccurredAt.ShouldBe(At);
        message.ProcessedAt.ShouldBeNull();
        using var payload = JsonDocument.Parse(message.Payload);
        payload.RootElement.GetProperty("submissionId").GetGuid().ShouldBe(submissionId);
        payload.RootElement.GetProperty("problemVersion").GetInt32().ShouldBe(1);
        JsonSerializer.Deserialize<GradeRequested>(message.Payload, WorkerJson)
            .ShouldBe(Request(submissionId));
    }

    [Fact]
    public void Create_Should_GiveEachMessageItsOwnId_When_CreatedTwice()
    {
        var first = OutboxMessage.Create(Subjects.RunsCreated, Request(Guid.NewGuid()), At);
        var second = OutboxMessage.Create(Subjects.RunsCreated, Request(Guid.NewGuid()), At);

        first.Id.ShouldNotBe(second.Id);   // the Id is the JetStream MsgId (MQ-02)
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_Should_Throw_When_SubjectIsBlank(string subject)
    {
        Should.Throw<ArgumentException>(() => OutboxMessage.Create(subject, Request(Guid.NewGuid()), At));
    }

    [Fact]
    public void MarkProcessed_Should_KeepTheFirstTimeAndClearTheError_When_CalledTwice()
    {
        var message = OutboxMessage.Create(Subjects.SubmissionsCreated, Request(Guid.NewGuid()), At);
        message.RecordFailure("nats: timeout");

        message.MarkProcessed(At.AddSeconds(1));
        message.MarkProcessed(At.AddSeconds(9));

        message.ProcessedAt.ShouldBe(At.AddSeconds(1));
        message.Error.ShouldBeNull();
    }

    [Fact]
    public void RecordFailure_Should_KeepTheRowUnprocessedAndTruncate_When_ErrorIsLong()
    {
        var message = OutboxMessage.Create(Subjects.SubmissionsCreated, Request(Guid.NewGuid()), At);

        message.RecordFailure(new string('e', OutboxMessage.MaxErrorLength + 1));

        message.ProcessedAt.ShouldBeNull();
        message.Error!.Length.ShouldBe(OutboxMessage.MaxErrorLength);
    }

    [Fact]
    public void RecordFailure_Should_NotCountAnAttemptOrDefer_When_TheBrokerWasUnreachable()
    {
        var message = OutboxMessage.Create(Subjects.SubmissionsCreated, Request(Guid.NewGuid()), At);

        message.RecordFailure("nats: connection refused");

        message.Attempts.ShouldBe(0);
        message.NextAttemptAt.ShouldBeNull();   // an outage: retry with the next batch
    }

    [Fact]
    public void RecordRejection_Should_CountTheAttemptAndBackOff_When_TheBrokerRefusedTheRow()
    {
        var message = OutboxMessage.Create(Subjects.SubmissionsCreated, Request(Guid.NewGuid()), At);

        message.RecordRejection("no responders", At);
        message.RecordRejection("no responders", At.AddSeconds(5));

        message.Attempts.ShouldBe(2);
        message.NextAttemptAt.ShouldBe(At.AddSeconds(5) + TimeSpan.FromSeconds(10));
        message.ProcessedAt.ShouldBeNull();
        message.Error.ShouldBe("no responders");
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 10)]
    [InlineData(3, 20)]
    [InlineData(7, 300)]
    [InlineData(50, 300)]
    public void RetryDelay_Should_DoubleUpToFiveMinutes_When_AttemptsGrow(int attempts, int seconds)
    {
        OutboxMessage.RetryDelay(attempts).ShouldBe(TimeSpan.FromSeconds(seconds));
    }
}
