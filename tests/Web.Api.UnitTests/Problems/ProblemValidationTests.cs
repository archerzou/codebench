using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;

namespace Web.Api.UnitTests.Problems;

public sealed class ProblemValidationTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

    private static ProblemValidation Pending() => ProblemValidation.Start(Guid.NewGuid(), new string('f', 64), Now);

    [Fact]
    public void Complete_Should_Pass_When_TheReferenceWasAccepted()
    {
        ProblemValidation validation = Pending();

        validation.Complete(Verdict.Accepted, null, "[]", Now.AddSeconds(3));

        (validation.Status, validation.Verdict, validation.CompletedAt).ShouldBe((ProblemValidationStatus.Passed, (Verdict?)Verdict.Accepted, (DateTime?)Now.AddSeconds(3)));
    }

    [Theory]
    [InlineData(Verdict.WrongAnswer)]
    [InlineData(Verdict.BudgetExceeded)]   // the reference itself is over budget: fix the budgets first
    [InlineData(Verdict.CompileError)]
    [InlineData(Verdict.InternalError)]
    public void Complete_Should_Fail_When_TheReferenceWasNotAccepted(Verdict verdict)
    {
        ProblemValidation validation = Pending();

        validation.Complete(verdict, "error CS1002", "[]", Now);

        validation.Status.ShouldBe(ProblemValidationStatus.Failed);
        validation.CompilerOutput.ShouldBe("error CS1002");
    }

    [Fact]
    public void Complete_Should_KeepTheFirstResult_When_Redelivered()
    {
        ProblemValidation validation = Pending();
        validation.Complete(Verdict.Accepted, null, "[1]", Now);

        validation.Complete(Verdict.WrongAnswer, null, "[2]", Now.AddMinutes(1));
        validation.Fail(Now.AddMinutes(2));

        (validation.Status, validation.ResultsJson).ShouldBe((ProblemValidationStatus.Passed, "[1]"));
    }

    [Fact]
    public void Complete_Should_CapCompilerOutput_When_Huge()
    {
        ProblemValidation validation = Pending();

        validation.Complete(Verdict.CompileError, new string('e', ProblemValidation.MaxCompilerOutputLength + 50), null, Now);

        validation.CompilerOutput!.Length.ShouldBe(ProblemValidation.MaxCompilerOutputLength);
    }
}
