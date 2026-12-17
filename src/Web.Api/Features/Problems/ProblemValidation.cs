using Web.Api.Common;
using Web.Api.Features.Submissions;

namespace Web.Api.Features.Problems;

/// <summary>
/// One run of a draft's <b>reference solution</b> through the real worker and sandbox against all its tests (3A.4, guide 09
/// "Validate before publish"). <see cref="Fingerprint"/> is a hash of exactly what ran — content, tests and the code — so
/// Publish accepts only a passing validation of the draft as it is now. Not a <see cref="Submission"/>: it isn't a
/// learner's attempt, and it goes away with its draft (FK cascade), so a draft stays deletable.
/// </summary>
public sealed class ProblemValidation : Entity
{
    /// <summary>Compiler output beyond this is cut (same bound as a submission's).</summary>
    public const int MaxCompilerOutputLength = Submission.MaxCompilerOutputLength;

    private ProblemValidation()
    {
    }

    public Guid Id { get; private set; }

    public Guid ProblemId { get; private set; }

    /// <summary>Lowercase hex SHA-256; also names the validation bundle (<c>{slug}/validate-{fingerprint}</c>).</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    public ProblemValidationStatus Status { get; private set; }

    /// <summary>The worker's verdict; set once the run finished.</summary>
    public Verdict? Verdict { get; private set; }

    public string? CompilerOutput { get; private set; }

    /// <summary>Per-test outcomes as JSON (name, hidden, passed, elapsedMicros, allocatedBytes, message): admin-only.</summary>
    public string? ResultsJson { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    public static ProblemValidation Start(Guid problemId, string fingerprint, DateTime createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);

        var validation = new ProblemValidation
        {
            Id = Guid.CreateVersion7(),
            ProblemId = problemId,
            Fingerprint = fingerprint,
            Status = ProblemValidationStatus.Pending,
            CreatedAt = createdAt
        };
        validation.Raise(new ProblemValidationCreatedDomainEvent(validation.Id, problemId, fingerprint));

        return validation;
    }

    /// <summary>
    /// Pending → Passed when the reference was <see cref="Submissions.Verdict.Accepted"/>, else Failed. A finished
    /// validation is left alone and the call still succeeds: a redelivered result changes nothing (MQ-03, DM-02).
    /// </summary>
    public Result Complete(Verdict verdict, string? compilerOutput, string? resultsJson, DateTime completedAt)
    {
        if (Status != ProblemValidationStatus.Pending)
        {
            return Result.Success();
        }

        Status = verdict == Submissions.Verdict.Accepted ? ProblemValidationStatus.Passed : ProblemValidationStatus.Failed;
        Verdict = verdict;
        CompilerOutput = string.IsNullOrEmpty(compilerOutput) ? null : compilerOutput.Truncate(MaxCompilerOutputLength);
        ResultsJson = resultsJson;
        CompletedAt = completedAt;
        return Result.Success();
    }

    /// <summary>Pending → Failed without a verdict (the worker sent one this API doesn't know). Idempotent.</summary>
    public Result Fail(DateTime completedAt)
    {
        if (Status == ProblemValidationStatus.Pending)
        {
            Status = ProblemValidationStatus.Failed;
            CompletedAt = completedAt;
        }

        return Result.Success();
    }
}
