namespace Web.Api.Common;

public static class RateLimitingPolicies
{
    public const string Authentication = "authentication";

    /// <summary><c>POST /submissions</c>: per signed-in user (default 10 per minute, <c>RateLimiting:Submissions</c>).</summary>
    public const string Submissions = "submissions";

    /// <summary>
    /// <c>POST /runs</c>: anonymous callers per client IP (default 5 per minute, <c>RateLimiting:AnonymousRuns</c>);
    /// signed-in callers per user (default 20 per minute, <c>RateLimiting:Runs</c>), so one shared address (an office,
    /// a classroom) doesn't throttle people who have signed in.
    /// </summary>
    public const string AnonymousRuns = "anonymous-runs";
}
