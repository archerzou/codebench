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

    /// <summary>
    /// A signed-in caller without <c>submissions:create</c> — in practice a disabled account (it holds no permissions).
    /// Same gate as <c>POST /submissions</c>, so a disabled user can't queue grading work they could never read back.
    /// </summary>
    public static readonly Error NotAllowed = Error.Forbidden(
        "Submissions.NotAllowed",
        "Your account can't run code right now.");

    /// <summary>The submission's problem has no live version (and so no bundle) to grade against (admin regrade, 3A.6).</summary>
    public static Error NotRegradable(Guid submissionId) => Error.Conflict(
        "Submissions.NotRegradable",
        $"The problem of submission '{submissionId}' has no published version to grade against");

    /// <summary>Admin list filter (verdict / kind) that isn't a known name.</summary>
    public static readonly Error InvalidFilter = Error.Problem(
        "Submissions.InvalidFilter",
        "Unknown verdict or kind. Use a name such as verdict=accepted or kind=submit.");

    /// <summary>A Graded submission can't fail afterwards, nor a Failed one be graded (DM-02).</summary>
    public static Error AlreadyFinal(Guid submissionId, SubmissionStatus status) => Error.Conflict(
        "Submissions.AlreadyFinal",
        $"The submission '{submissionId}' is already {status}");
}
