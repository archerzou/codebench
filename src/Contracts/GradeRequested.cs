namespace CodeBench.Contracts;

/// <summary>
/// Published by the API (via the outbox) when a run or submission needs grading.
/// Carries the problem slug + version, never the hidden tests: the worker fetches the
/// versioned problem bundle (<c>{slug}/v{version}</c>) from the NATS object store.
/// <para>
/// <see cref="BundleKey"/> (added in 3A.4, MQ-05: optional, older messages lack it) names another bundle of the same
/// problem instead: an admin's <b>validation</b> of a draft (<see cref="Buckets.ValidationBundleKey"/>, version 0) runs the
/// reference solution against the draft's tests before they are published. <see cref="SubmissionId"/> then carries the
/// validation's id, and the result comes back on <see cref="Subjects.Graded"/> like any other.
/// </para>
/// </summary>
public sealed record GradeRequested(
    Guid SubmissionId,
    string ProblemSlug,
    int ProblemVersion,
    string GraderKind,
    bool IncludeHidden,
    string Code,
    int TimeoutSeconds,
    int MemoryMb,
    string? BundleKey = null);
