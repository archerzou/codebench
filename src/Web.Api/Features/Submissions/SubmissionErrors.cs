using Web.Api.Common;

namespace Web.Api.Features.Submissions;

public static class SubmissionErrors
{
    /// <summary>Missing, or not the caller's (EP-02: don't leak existence).</summary>
    public static Error NotFound(Guid submissionId) => Error.NotFound(
        "Submissions.NotFound",
        $"The submission with the Id = '{submissionId}' was not found");

    /// <summary>The caller already has <paramref name="limit"/> Submits waiting for a verdict (guide 02 §5).</summary>
    public static Error TooManyInFlight(int limit) => Error.Conflict(
        "Submissions.TooManyInFlight",
        $"You already have {limit} submissions being graded. Wait for a result, then submit again.");

    /// <summary>Running code against a non-free problem needs a session (anonymous Runs are for free problems only).</summary>
    public static readonly Error SignInRequired = Error.Unauthorized(
        "Submissions.SignInRequired",
        "Sign in to run code against this problem.");

    /// <summary>A Graded submission can't fail afterwards, nor a Failed one be graded (DM-02).</summary>
    public static Error AlreadyFinal(Guid submissionId, SubmissionStatus status) => Error.Conflict(
        "Submissions.AlreadyFinal",
        $"The submission '{submissionId}' is already {status}");
}
