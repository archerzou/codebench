namespace Web.Api.Features.Submissions;

/// <summary>
/// One test's outcome as stored (from <c>CodeBench.Contracts.TestOutcome</c>). <see cref="IsHidden"/> comes from the
/// API's own <c>TestCase</c> (matched by name), never from the worker, so a result can't relabel a hidden test.
/// </summary>
public sealed record SubmissionTestResultContent
{
    public required string TestName { get; init; }

    public bool IsHidden { get; init; }

    public bool Passed { get; init; }

    public long ElapsedMicros { get; init; }

    public long AllocatedBytes { get; init; }

    public string? Message { get; init; }

    /// <summary>Grader-specific JSON (SQL + plan for database problems, metrics for refactoring).</summary>
    public string? DetailsJson { get; init; }
}
