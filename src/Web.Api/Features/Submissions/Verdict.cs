namespace Web.Api.Features.Submissions;

/// <summary>
/// The grader's judgement — the same names as <c>CodeBench.Contracts.Verdicts</c> (the wire values), stored as text.
/// </summary>
public enum Verdict
{
    Accepted,
    WrongAnswer,
    CompileError,
    Timeout,
    BudgetExceeded,
    InternalError
}
