namespace Web.Api.Features.Admin;

/// <summary>
/// The advisory-lock key (DM-09, <c>AcquireForTransactionAsync</c>) that serialises lifecycle changes of one Published
/// problem: <c>ArchiveProblem</c> and <c>UpdateProblem</c>'s draft-copy creation take it on the original's id and re-read
/// the problem under it. Without it a first edit could create a draft copy right after an archive committed, leaving
/// an editable copy of an archived problem (PR #61 review).
/// </summary>
internal static class ProblemLock
{
    public static string Key(Guid problemId) => $"admin:problems:{problemId}";
}
