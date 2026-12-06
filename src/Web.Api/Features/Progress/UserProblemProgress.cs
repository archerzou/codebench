using Web.Api.Common;
using Web.Api.Features.Submissions;

namespace Web.Api.Features.Progress;

/// <summary>
/// A user's standing on one problem (composite key user + problem): best verdict, graded Submit attempts, first solve.
/// Updated by the results consumer for graded <see cref="SubmissionKind.Submit"/>s only (Runs are practice). The
/// consumer's idempotency (skip an already-Graded submission, MQ-03) is what keeps <see cref="Attempts"/> exact —
/// <see cref="RecordAttempt"/> itself counts every call.
/// </summary>
public sealed class UserProblemProgress : Entity
{
    private UserProblemProgress()
    {
    }

    public Guid UserId { get; private set; }

    public Guid ProblemId { get; private set; }

    public Verdict BestVerdict { get; private set; }

    public int Attempts { get; private set; }

    /// <summary>The first time an attempt was <see cref="Verdict.Accepted"/>; never moves afterwards.</summary>
    public DateTime? SolvedAt { get; private set; }

    /// <summary>Progress starts with the first counted attempt. Returns null for an InternalError (not the user's attempt).</summary>
    public static UserProblemProgress? Start(Guid userId, Guid problemId, Verdict verdict, DateTime gradedAt)
    {
        if (!Counts(verdict))
        {
            return null;
        }

        var progress = new UserProblemProgress { UserId = userId, ProblemId = problemId, BestVerdict = verdict };
        progress.Raise(new UserProblemProgressCreatedDomainEvent(userId, problemId));
        progress.RecordAttempt(verdict, gradedAt, isFirst: true);

        return progress;
    }

    /// <summary>One more graded Submit. Keeps the best verdict; the first Accepted sets <see cref="SolvedAt"/>.</summary>
    public void RecordAttempt(Verdict verdict, DateTime gradedAt) => RecordAttempt(verdict, gradedAt, isFirst: false);

    private void RecordAttempt(Verdict verdict, DateTime gradedAt, bool isFirst)
    {
        if (!Counts(verdict))
        {
            return;   // grading failed on our side - not an attempt by the user
        }

        Attempts++;
        if (isFirst || Rank(verdict) > Rank(BestVerdict))
        {
            BestVerdict = verdict;
        }

        if (verdict == Verdict.Accepted && SolvedAt is null)
        {
            SolvedAt = gradedAt;
            Raise(new ProblemSolvedDomainEvent(UserId, ProblemId, Attempts));
        }
    }

    private static bool Counts(Verdict verdict) => verdict != Verdict.InternalError;

    /// <summary>Best first: correct within budget, correct but over budget, wrong, too slow, didn't compile.</summary>
    private static int Rank(Verdict verdict) => verdict switch
    {
        Verdict.Accepted => 5,
        Verdict.BudgetExceeded => 4,
        Verdict.WrongAnswer => 3,
        Verdict.Timeout => 2,
        Verdict.CompileError => 1,
        _ => 0
    };
}
