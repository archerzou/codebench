using Web.Api.Common;

namespace Web.Api.Features.Submissions;

/// <summary>
/// One Run or Submit of user code against a published problem version (guide 02 §3). Lifecycle
/// <c>Pending → Running → Graded | Failed</c>; every transition is guarded and idempotent (DM-02), because the grading
/// result arrives over NATS and may be redelivered or arrive out of order (MQ-03).
/// </summary>
public sealed class Submission : Entity
{
    /// <summary>Upper bound for submitted code (guide 02 §5 validator); the column has the same limit.</summary>
    public const int MaxCodeLength = 64_000;

    /// <summary>Compiler output beyond this is cut — enough to point at every error, bounded for the row and the UI.</summary>
    public const int MaxCompilerOutputLength = 16_000;

    private Submission()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Null only for anonymous Runs on free problems.</summary>
    public Guid? UserId { get; private set; }

    public Guid ProblemId { get; private set; }

    /// <summary>The published <c>Problem.Version</c> this ran against (bundle <c>{slug}/v{version}</c>, ADR 0005).</summary>
    public int ProblemVersion { get; private set; }

    public SubmissionKind Kind { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public SubmissionStatus Status { get; private set; }

    /// <summary>Set exactly when <see cref="Status"/> is <see cref="SubmissionStatus.Graded"/>.</summary>
    public Verdict? Verdict { get; private set; }

    public string? CompilerOutput { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>When the submission reached a final state — Graded or Failed.</summary>
    public DateTime? GradedAt { get; private set; }

    public static Submission Create(
        Guid? userId,
        Guid problemId,
        int problemVersion,
        SubmissionKind kind,
        string code,
        DateTime createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(code.Length, MaxCodeLength);
        ArgumentOutOfRangeException.ThrowIfLessThan(problemVersion, 1);   // only published versions are gradeable
        if (kind == SubmissionKind.Submit && userId is null)
        {
            throw new ArgumentException("A Submit needs a user; only Runs can be anonymous.", nameof(userId));
        }

        var submission = new Submission
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            ProblemId = problemId,
            ProblemVersion = problemVersion,
            Kind = kind,
            Code = code,
            Status = SubmissionStatus.Pending,
            CreatedAt = createdAt
        };
        submission.Raise(new SubmissionCreatedDomainEvent(submission.Id, userId, problemId, kind));

        return submission;
    }

    /// <summary>
    /// Pending → Running. Idempotent; a late "running" signal after the result is ignored (no regression from a final
    /// state), so it never fails.
    /// </summary>
    public Result MarkRunning()
    {
        if (Status == SubmissionStatus.Pending)
        {
            Status = SubmissionStatus.Running;
        }

        return Result.Success();
    }

    /// <summary>
    /// Pending | Running → Graded (the result may arrive before any "running" signal). Grading twice is a no-op — the first
    /// verdict wins; a Failed submission can't be graded.
    /// </summary>
    public Result MarkGraded(Verdict verdict, string? compilerOutput, DateTime gradedAt)
    {
        if (Status == SubmissionStatus.Graded)
        {
            return Result.Success();
        }

        if (Status == SubmissionStatus.Failed)
        {
            return Result.Failure(SubmissionErrors.AlreadyFinal(Id, Status));
        }

        Status = SubmissionStatus.Graded;
        Verdict = verdict;
        CompilerOutput = Truncate(compilerOutput);
        GradedAt = gradedAt;
        Raise(new SubmissionGradedDomainEvent(Id, UserId, ProblemId, Kind, verdict));

        return Result.Success();
    }

    /// <summary>Pending | Running → Failed (grading gave up). Idempotent; a Graded submission can't fail.</summary>
    public Result MarkFailed(DateTime failedAt)
    {
        if (Status == SubmissionStatus.Failed)
        {
            return Result.Success();
        }

        if (Status == SubmissionStatus.Graded)
        {
            return Result.Failure(SubmissionErrors.AlreadyFinal(Id, Status));
        }

        Status = SubmissionStatus.Failed;
        GradedAt = failedAt;
        Raise(new SubmissionFailedDomainEvent(Id, UserId, ProblemId));

        return Result.Success();
    }

    private static string? Truncate(string? output)
    {
        if (string.IsNullOrEmpty(output))
        {
            return null;
        }

        return output.Length <= MaxCompilerOutputLength ? output : output[..MaxCompilerOutputLength];
    }
}
