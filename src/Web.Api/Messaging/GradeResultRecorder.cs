using System.Text.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Progress;
using Web.Api.Features.Submissions;

namespace Web.Api.Messaging;

/// <summary>
/// Applies one <see cref="GradeCompleted"/> to the database (2.6, guide 02 §7): the submission's verdict, one
/// <see cref="SubmissionTestResult"/> per test, and — for a signed-in Submit — the learner's
/// <see cref="UserProblemProgress"/>, all in <b>one</b> <c>SaveChangesAsync</c>, then drops <c>progress:{userId}</c>.
/// Idempotent (MQ-03): a submission that is already final is left alone, so a redelivered result changes nothing.
/// <list type="bullet">
/// <item><c>IsHidden</c> comes from the API's own test cases, never from the worker; a name we don't know is treated as
/// hidden, so it is redacted rather than leaked (QY-04).</item>
/// <item>The worker's output is not trusted blindly: blank or repeated test names are dropped, negative measures become
/// 0, and a verdict this API doesn't know fails the submission (nobody is left waiting on Pending).</item>
/// <item>Runs don't count as attempts — only Submits update progress.</item>
/// </list>
/// </summary>
internal sealed class GradeResultRecorder(
    ApplicationDbContext db,
    HybridCache cache,
    IDateTimeProvider clock,
    ILogger<GradeResultRecorder> logger)
{
    private static readonly JsonSerializerOptions ResultsJson = new(JsonSerializerDefaults.Web);

    public enum Outcome
    {
        /// <summary>Verdict, test results and progress saved.</summary>
        Graded,

        /// <summary>The worker sent a verdict this API doesn't know; the submission is marked Failed.</summary>
        FailedUnknownVerdict,

        /// <summary>Already Graded or Failed (a redelivery, or a late result): nothing changed.</summary>
        AlreadyFinal,

        /// <summary>No such submission (e.g. deleted meanwhile): nothing to do.</summary>
        UnknownSubmission
    }

    public async Task<Outcome> RecordAsync(GradeCompleted result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);

        Submission? submission = await db.Submissions.SingleOrDefaultAsync(s => s.Id == result.SubmissionId, cancellationToken);
        if (submission is null)
        {
            // An admin's validation run (3A.4) comes back on the same subject, under the validation's id.
            ProblemValidation? validation = await db.ProblemValidations.SingleOrDefaultAsync(v => v.Id == result.SubmissionId, cancellationToken);
            if (validation is not null)
            {
                return await RecordValidationAsync(validation, result, cancellationToken);
            }

            logger.LogWarning("Grade result for unknown submission {SubmissionId} ignored", result.SubmissionId);
            return Outcome.UnknownSubmission;
        }

        if (submission.Status is SubmissionStatus.Graded or SubmissionStatus.Failed)
        {
            logger.LogInformation("Grade result for {SubmissionId} ignored: already {Status}", submission.Id, submission.Status);
            return Outcome.AlreadyFinal;
        }

        DateTime now = clock.UtcNow;
        if (!TryParseVerdict(result.Verdict, out Verdict verdict))
        {
            logger.LogError("Grade result for {SubmissionId} has unknown verdict {Verdict}; marking it failed", submission.Id, result.Verdict);
            submission.MarkFailed(now);
            await db.SaveChangesAsync(cancellationToken);
            return Outcome.FailedUnknownVerdict;
        }

        submission.MarkGraded(verdict, result.CompilerOutput, now);
        db.SubmissionTestResults.AddRange(await TestResultsAsync(submission, result.Tests, cancellationToken));
        if (submission is { Kind: SubmissionKind.Submit, UserId: { } userId })
        {
            await RecordAttemptAsync(userId, submission.ProblemId, verdict, now, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);   // verdict + results + progress together

        if (submission.UserId is { } owner)
        {
            await cache.RemoveAsync(ProgressCacheKeys.ForUser(owner), cancellationToken);
        }

        return Outcome.Graded;
    }

    /// <summary>
    /// A validation run's result (3A.4): Passed when the reference was Accepted, else Failed; per-test outcomes kept as
    /// JSON for the admin editor (hidden flags from the API's own tests, unknown names treated as hidden). Idempotent.
    /// </summary>
    private async Task<Outcome> RecordValidationAsync(ProblemValidation validation, GradeCompleted result, CancellationToken cancellationToken)
    {
        if (validation.Status != ProblemValidationStatus.Pending)
        {
            return Outcome.AlreadyFinal;
        }

        DateTime now = clock.UtcNow;
        if (!TryParseVerdict(result.Verdict, out Verdict verdict))
        {
            logger.LogError("Validation result for {ValidationId} has unknown verdict {Verdict}; marking it failed", validation.Id, result.Verdict);
            validation.Fail(now);
            await db.SaveChangesAsync(cancellationToken);
            return Outcome.FailedUnknownVerdict;
        }

        Dictionary<string, bool> hiddenByName = await db.TestCases.AsNoTracking()
            .Where(t => t.ProblemId == validation.ProblemId)
            .ToDictionaryAsync(t => t.Name, t => t.IsHidden, StringComparer.Ordinal, cancellationToken);

        List<ValidationTestOutcome> tests = [.. Outcomes(result.Tests)
            .Where(t => !string.IsNullOrWhiteSpace(t.Name))
            .Select(t => new ValidationTestOutcome(
                t.Name,                                                // exact: the budget lookup matches on it too
                hiddenByName.GetValueOrDefault(t.Name, true),          // unknown → hidden
                t.Passed,
                Math.Max(0, t.ElapsedMicros),
                Math.Max(0, t.AllocatedBytes),
                t.Message))];

        validation.Complete(verdict, result.CompilerOutput, JsonSerializer.Serialize(tests, ResultsJson), now);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Validation {ValidationId} of problem {ProblemId}: {Verdict}", validation.Id, validation.ProblemId, verdict);
        return Outcome.Graded;
    }

    /// <summary>The worker's list may be missing from a malformed message, whatever the contract's nullability says.</summary>
    private static IEnumerable<TestOutcome> Outcomes(IReadOnlyList<TestOutcome>? tests) => tests ?? [];

    /// <summary>One test of a validation run, stored as camelCase JSON (read by <c>GetProblemValidation</c>).</summary>
    private sealed record ValidationTestOutcome(string Name, bool Hidden, bool Passed, long ElapsedMicros, long AllocatedBytes, string? Message);

    /// <summary>Exact member names only (the wire uses <c>Contracts.Verdicts</c>); numbers and unknown names fail.</summary>
    internal static bool TryParseVerdict(string? value, out Verdict verdict)
    {
        verdict = default;
        return !string.IsNullOrWhiteSpace(value)
               && !value.Any(char.IsAsciiDigit)
               && Enum.TryParse(value, ignoreCase: false, out verdict)
               && Enum.IsDefined(verdict)
               && string.Equals(verdict.ToString(), value, StringComparison.Ordinal);   // Enum.TryParse trims; the wire must not
    }

    private async Task<List<SubmissionTestResult>> TestResultsAsync(
        Submission submission, IReadOnlyList<TestOutcome>? outcomes, CancellationToken cancellationToken)
    {
        if (outcomes is not { Count: > 0 })
        {
            return [];
        }

        // Visibility only from the version this submission ran against (PR #62 review): publishing a draft copy replaces the
        // live tests in place, so a late v1 result must not take v2's flags — a v1 hidden "Secret" could be a visible test
        // in v2 and leak v1's expected value. One statement checks the version and reads the tests together; once the
        // problem has moved on, nothing matches and every outcome stays hidden (unknown → hidden).
        Guid problemId = submission.ProblemId;
        int version = submission.ProblemVersion;
        Dictionary<string, bool> hiddenByName = await db.TestCases.AsNoTracking()
            .Where(t => t.ProblemId == problemId && db.Problems.Any(p => p.Id == problemId && p.Version == version))
            .ToDictionaryAsync(t => t.Name, t => t.IsHidden, StringComparer.Ordinal, cancellationToken);

        HashSet<string> seen = new(StringComparer.Ordinal);
        List<SubmissionTestResult> results = [];
        foreach (TestOutcome outcome in outcomes)
        {
            string? name = outcome.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > SubmissionTestResult.MaxTestNameLength || !seen.Add(name))
            {
                logger.LogWarning("Submission {SubmissionId}: dropped a test outcome with a blank, oversized or repeated name", submission.Id);
                continue;
            }

            results.Add(SubmissionTestResult.Create(submission.Id, new SubmissionTestResultContent
            {
                TestName = name,
                IsHidden = hiddenByName.GetValueOrDefault(name, true),   // unknown → hidden: redact, never leak
                Passed = outcome.Passed,
                ElapsedMicros = Math.Max(0, outcome.ElapsedMicros),
                AllocatedBytes = Math.Max(0, outcome.AllocatedBytes),
                Message = outcome.Message,
                DetailsJson = outcome.Details?.GetRawText()
            }));
        }

        return results;
    }

    private async Task RecordAttemptAsync(Guid userId, Guid problemId, Verdict verdict, DateTime gradedAt, CancellationToken cancellationToken)
    {
        UserProblemProgress? progress = await db.UserProblemProgress
            .SingleOrDefaultAsync(p => p.UserId == userId && p.ProblemId == problemId, cancellationToken);

        if (progress is not null)
        {
            progress.RecordAttempt(verdict, gradedAt);
        }
        else if (UserProblemProgress.Start(userId, problemId, verdict, gradedAt) is { } started)
        {
            db.UserProblemProgress.Add(started);   // two first results racing: the loser's save fails and is redelivered
        }
    }
}
