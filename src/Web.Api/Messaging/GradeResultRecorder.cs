using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Web.Api.Common;
using Web.Api.Database;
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

        Dictionary<string, bool> hiddenByName = await db.TestCases.AsNoTracking()
            .Where(t => t.ProblemId == submission.ProblemId)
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
