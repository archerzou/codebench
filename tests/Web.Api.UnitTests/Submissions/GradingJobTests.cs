using System.Text.Json;
using CodeBench.Contracts;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Messaging;

namespace Web.Api.UnitTests.Submissions;

/// <summary>The submission's kind alone decides the subject and whether hidden tests run (2.2.1 / 2.2.2).</summary>
public sealed class GradingJobTests
{
    private static readonly DateTime At = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
    private static readonly GradingJob.ProblemTarget Target = new("sum-of-evens", 3, GraderKind.SecureCoding, 10, 256);

    [Theory]
    [InlineData(SubmissionKind.Run, Subjects.RunsCreated, false)]
    [InlineData(SubmissionKind.Submit, Subjects.SubmissionsCreated, true)]
    public void For_Should_PickSubjectAndHiddenTests_When_KindDiffers(SubmissionKind kind, string subject, bool includeHidden)
    {
        var submission = Submission.Create(Guid.NewGuid(), Guid.NewGuid(), 3, kind, "code", At);

        OutboxMessage message = GradingJob.For(submission, Target, At);

        message.Type.ShouldBe(subject);
        message.OccurredAt.ShouldBe(At);
        JsonSerializer.Deserialize<GradeRequested>(message.Payload, JsonSerializerOptions.Web)
            .ShouldBe(new GradeRequested(submission.Id, "sum-of-evens", 3, "secure-coding", includeHidden, "code", 10, 256));
    }

    [Fact]
    public void For_Should_Throw_When_VersionDiffersFromTheSubmission()
    {
        var submission = Submission.Create(Guid.NewGuid(), Guid.NewGuid(), 2, SubmissionKind.Submit, "code", At);

        Should.Throw<ArgumentException>(() => GradingJob.For(submission, Target, At));
    }
}
