using Web.Api.Common;
using Web.Api.Features.Submissions;

namespace Web.Api.UnitTests.Submissions;

/// <summary>2.1.1: <c>Pending → Running → Graded | Failed</c>, guarded and idempotent (DM-02, MQ-03).</summary>
public sealed class SubmissionTests
{
    private static readonly DateTime CreatedAt = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime GradedAt = CreatedAt.AddSeconds(3);
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid ProblemId = Guid.NewGuid();

    private static Submission NewSubmit() =>
        Submission.Create(UserId, ProblemId, problemVersion: 1, SubmissionKind.Submit, "public class Solution { }", CreatedAt);

    [Fact]
    public void Create_Should_StartPendingAndRaiseCreated_When_Valid()
    {
        Submission submission = NewSubmit();

        submission.Status.ShouldBe(SubmissionStatus.Pending);
        submission.Verdict.ShouldBeNull();
        submission.GradedAt.ShouldBeNull();
        submission.ProblemVersion.ShouldBe(1);
        submission.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new SubmissionCreatedDomainEvent(submission.Id, UserId, ProblemId, SubmissionKind.Submit));
    }

    [Fact]
    public void Create_Should_AllowAnonymousRun_When_KindIsRun()
    {
        var run = Submission.Create(null, ProblemId, 1, SubmissionKind.Run, "code", CreatedAt);

        run.UserId.ShouldBeNull();
        run.Kind.ShouldBe(SubmissionKind.Run);
    }

    [Fact]
    public void Create_Should_Throw_When_SubmitHasNoUser()
    {
        Should.Throw<ArgumentException>(() => Submission.Create(null, ProblemId, 1, SubmissionKind.Submit, "code", CreatedAt));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_Should_Throw_When_CodeIsBlank(string code)
    {
        Should.Throw<ArgumentException>(() => Submission.Create(UserId, ProblemId, 1, SubmissionKind.Submit, code, CreatedAt));
    }

    [Fact]
    public void Create_Should_Throw_When_CodeIsTooLong()
    {
        string code = new('x', Submission.MaxCodeLength + 1);

        Should.Throw<ArgumentOutOfRangeException>(() => Submission.Create(UserId, ProblemId, 1, SubmissionKind.Submit, code, CreatedAt));
    }

    [Fact]
    public void Create_Should_Throw_When_ProblemVersionIsUnpublished()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Submission.Create(UserId, ProblemId, 0, SubmissionKind.Submit, "code", CreatedAt));
    }

    [Fact]
    public void MarkRunning_Should_MovePendingToRunning_When_CalledTwice()
    {
        Submission submission = NewSubmit();

        submission.MarkRunning().IsSuccess.ShouldBeTrue();
        submission.MarkRunning().IsSuccess.ShouldBeTrue();

        submission.Status.ShouldBe(SubmissionStatus.Running);
    }

    [Fact]
    public void MarkRunning_Should_NotRegress_When_AlreadyGraded()
    {
        Submission submission = NewSubmit();
        submission.MarkGraded(Verdict.Accepted, null, GradedAt);

        submission.MarkRunning().IsSuccess.ShouldBeTrue();

        submission.Status.ShouldBe(SubmissionStatus.Graded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MarkGraded_Should_SetVerdictAndRaiseOnce_When_PendingOrRunning(bool running)
    {
        Submission submission = NewSubmit();
        submission.ClearDomainEvents();
        if (running)
        {
            submission.MarkRunning();
        }

        submission.MarkGraded(Verdict.WrongAnswer, "warning CS0168", GradedAt).IsSuccess.ShouldBeTrue();
        submission.MarkGraded(Verdict.Accepted, null, GradedAt.AddSeconds(1)).IsSuccess.ShouldBeTrue();   // redelivery

        submission.Status.ShouldBe(SubmissionStatus.Graded);
        submission.Verdict.ShouldBe(Verdict.WrongAnswer);   // the first verdict wins
        submission.CompilerOutput.ShouldBe("warning CS0168");
        submission.GradedAt.ShouldBe(GradedAt);
        submission.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new SubmissionGradedDomainEvent(submission.Id, UserId, ProblemId, SubmissionKind.Submit, Verdict.WrongAnswer));
    }

    [Fact]
    public void MarkGraded_Should_TruncateCompilerOutput_When_TooLong()
    {
        Submission submission = NewSubmit();

        submission.MarkGraded(Verdict.CompileError, new string('e', Submission.MaxCompilerOutputLength + 50), GradedAt);

        submission.CompilerOutput!.Length.ShouldBe(Submission.MaxCompilerOutputLength);
    }

    [Fact]
    public void MarkGraded_Should_ReturnConflict_When_AlreadyFailed()
    {
        Submission submission = NewSubmit();
        submission.MarkFailed(GradedAt);

        Result result = submission.MarkGraded(Verdict.Accepted, null, GradedAt);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Submissions.AlreadyFinal");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        submission.Status.ShouldBe(SubmissionStatus.Failed);
    }

    [Fact]
    public void MarkFailed_Should_FailOnceAndRaise_When_CalledTwice()
    {
        Submission submission = NewSubmit();
        submission.ClearDomainEvents();

        submission.MarkFailed(GradedAt).IsSuccess.ShouldBeTrue();
        submission.MarkFailed(GradedAt.AddSeconds(5)).IsSuccess.ShouldBeTrue();

        submission.Status.ShouldBe(SubmissionStatus.Failed);
        submission.Verdict.ShouldBeNull();
        submission.GradedAt.ShouldBe(GradedAt);
        submission.DomainEvents.ShouldHaveSingleItem().ShouldBe(new SubmissionFailedDomainEvent(submission.Id, UserId, ProblemId));
    }

    [Fact]
    public void MarkFailed_Should_ReturnConflict_When_AlreadyGraded()
    {
        Submission submission = NewSubmit();
        submission.MarkGraded(Verdict.Accepted, null, GradedAt);

        Result result = submission.MarkFailed(GradedAt);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Submissions.AlreadyFinal");
        submission.Status.ShouldBe(SubmissionStatus.Graded);
    }
}
