namespace Web.Api.Features.Submissions;

/// <summary>
/// <c>Pending → Running → Graded | Failed</c> (DM-02). <see cref="Failed"/> means grading itself broke (worker or sandbox
/// gave up); a submission the grader judged — even <see cref="Verdict.InternalError"/> — is <see cref="Graded"/>.
/// </summary>
public enum SubmissionStatus
{
    Pending,
    Running,
    Graded,
    Failed
}
