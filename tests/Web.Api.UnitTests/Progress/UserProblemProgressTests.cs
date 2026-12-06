using Web.Api.Features.Progress;
using Web.Api.Features.Submissions;

namespace Web.Api.UnitTests.Progress;

/// <summary>2.1.4: best verdict, attempts and the first solve; grading failures on our side don't count.</summary>
public sealed class UserProblemProgressTests
{
    private static readonly DateTime At = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid ProblemId = Guid.NewGuid();

    [Fact]
    public void Start_Should_CountTheFirstAttempt_When_VerdictCounts()
    {
        UserProblemProgress progress = UserProblemProgress.Start(UserId, ProblemId, Verdict.WrongAnswer, At)!;

        progress.Attempts.ShouldBe(1);
        progress.BestVerdict.ShouldBe(Verdict.WrongAnswer);
        progress.SolvedAt.ShouldBeNull();
        progress.DomainEvents.ShouldHaveSingleItem().ShouldBe(new UserProblemProgressCreatedDomainEvent(UserId, ProblemId));
    }

    [Fact]
    public void Start_Should_ReturnNull_When_GradingFailedOnOurSide()
    {
        UserProblemProgress.Start(UserId, ProblemId, Verdict.InternalError, At).ShouldBeNull();
    }

    [Fact]
    public void Start_Should_MarkSolved_When_FirstAttemptIsAccepted()
    {
        UserProblemProgress progress = UserProblemProgress.Start(UserId, ProblemId, Verdict.Accepted, At)!;

        progress.SolvedAt.ShouldBe(At);
        progress.DomainEvents.ShouldContain(new ProblemSolvedDomainEvent(UserId, ProblemId, 1));
    }

    [Theory]
    [InlineData(Verdict.CompileError, Verdict.Timeout, Verdict.Timeout)]
    [InlineData(Verdict.Timeout, Verdict.WrongAnswer, Verdict.WrongAnswer)]
    [InlineData(Verdict.WrongAnswer, Verdict.BudgetExceeded, Verdict.BudgetExceeded)]
    [InlineData(Verdict.BudgetExceeded, Verdict.Accepted, Verdict.Accepted)]
    [InlineData(Verdict.Accepted, Verdict.WrongAnswer, Verdict.Accepted)]
    [InlineData(Verdict.BudgetExceeded, Verdict.CompileError, Verdict.BudgetExceeded)]
    public void RecordAttempt_Should_KeepTheBestVerdict_When_AttemptsDiffer(Verdict first, Verdict second, Verdict best)
    {
        UserProblemProgress progress = UserProblemProgress.Start(UserId, ProblemId, first, At)!;

        progress.RecordAttempt(second, At.AddMinutes(1));

        progress.BestVerdict.ShouldBe(best);
        progress.Attempts.ShouldBe(2);
    }

    [Fact]
    public void RecordAttempt_Should_KeepTheFirstSolve_When_AcceptedAgain()
    {
        UserProblemProgress progress = UserProblemProgress.Start(UserId, ProblemId, Verdict.WrongAnswer, At)!;
        progress.ClearDomainEvents();

        progress.RecordAttempt(Verdict.Accepted, At.AddMinutes(1));
        progress.RecordAttempt(Verdict.Accepted, At.AddMinutes(2));

        progress.SolvedAt.ShouldBe(At.AddMinutes(1));
        progress.Attempts.ShouldBe(3);
        progress.DomainEvents.ShouldHaveSingleItem().ShouldBe(new ProblemSolvedDomainEvent(UserId, ProblemId, 2));
    }

    [Fact]
    public void RecordAttempt_Should_IgnoreInternalError_When_GradingFailedOnOurSide()
    {
        UserProblemProgress progress = UserProblemProgress.Start(UserId, ProblemId, Verdict.WrongAnswer, At)!;

        progress.RecordAttempt(Verdict.InternalError, At.AddMinutes(1));

        progress.Attempts.ShouldBe(1);
        progress.BestVerdict.ShouldBe(Verdict.WrongAnswer);
    }
}
