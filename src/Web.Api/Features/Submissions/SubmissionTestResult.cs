using Web.Api.Common;

namespace Web.Api.Features.Submissions;

/// <summary>
/// One row per test of a graded <see cref="Submission"/>, keyed by (submission, test name) — test names are unique per
/// problem. For hidden tests, public routes expose only name, pass/fail, timings and a generic message (QY-04).
/// </summary>
public sealed class SubmissionTestResult : Entity
{
    /// <summary>Grader messages beyond this are cut; the column has the same limit.</summary>
    public const int MaxMessageLength = 2_000;

    /// <summary>Same limit as <c>test_cases.name</c>.</summary>
    public const int MaxTestNameLength = 200;

    private SubmissionTestResult()
    {
    }

    public Guid SubmissionId { get; private set; }

    public string TestName { get; private set; } = string.Empty;

    public bool IsHidden { get; private set; }

    public bool Passed { get; private set; }

    public long ElapsedMicros { get; private set; }

    public long AllocatedBytes { get; private set; }

    public string? Message { get; private set; }

    public string? DetailsJson { get; private set; }

    public static SubmissionTestResult Create(Guid submissionId, SubmissionTestResultContent content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content.TestName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(content.TestName.Length, MaxTestNameLength);
        ArgumentOutOfRangeException.ThrowIfNegative(content.ElapsedMicros);
        ArgumentOutOfRangeException.ThrowIfNegative(content.AllocatedBytes);

        return new SubmissionTestResult
        {
            SubmissionId = submissionId,
            TestName = content.TestName,
            IsHidden = content.IsHidden,
            Passed = content.Passed,
            ElapsedMicros = content.ElapsedMicros,
            AllocatedBytes = content.AllocatedBytes,
            Message = Truncate(content.Message),
            DetailsJson = string.IsNullOrWhiteSpace(content.DetailsJson) ? null : content.DetailsJson
        };
    }

    private static string? Truncate(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return null;
        }

        return message.Truncate(MaxMessageLength);
    }
}
