using Web.Api.Common;

namespace Web.Api.Features.Problems;

public static class ProblemErrors
{
    /// <summary>Missing, or not visible to the caller (Draft/Archived, or a Pro track) — don't leak existence (EP-02).</summary>
    public static Error NotFound(string slug) => Error.NotFound(
        "Problems.NotFound",
        $"The problem '{slug}' was not found");

    public static Error NotFoundById(Guid problemId) => Error.NotFound(
        "Problems.NotFound",
        $"The problem with the Id = '{problemId}' was not found");

    public static readonly Error InvalidFilter = Error.Problem(
        "Problems.InvalidFilter",
        "Unknown track or difficulty. Use a name such as track=algorithms or difficulty=easy.");

    public static Error CannotPublishArchived(string slug) => Error.Conflict(
        "Problems.CannotPublishArchived",
        $"The problem '{slug}' is archived and cannot be published again");

    public static Error CannotArchiveDraft(string slug) => Error.Conflict(
        "Problems.CannotArchiveDraft",
        $"The problem '{slug}' is a draft; delete it instead of archiving it");

    /// <summary>Admin list filter (status / track) that isn't a known name.</summary>
    public static readonly Error InvalidAdminFilter = Error.Problem(
        "Problems.InvalidFilter",
        "Unknown status or track. Use a name such as status=draft or track=algorithms.");

    public static Error NotEditable(string slug, ProblemStatus status) => Error.Conflict(
        "Problems.NotEditable",
        status == ProblemStatus.Archived
            ? $"The problem '{slug}' is archived and can't be edited"
            : $"The problem '{slug}' is {status}; only drafts are edited (a published problem through its draft copy)");

    public static Error SlugLocked(string slug) => Error.Problem(
        "Problems.SlugLocked",
        $"The slug '{slug}' can't change after the first publish: URLs, submissions and bundles depend on it");

    public static Error SlugTaken(string slug) => Error.Conflict(
        "Problems.SlugTaken",
        $"Another problem already uses the slug '{slug}'");

    /// <summary>Stale <c>If-Match</c> (DM-07): someone saved the problem after the caller loaded it.</summary>
    public static Error VersionMismatch(Guid problemId) => Error.Conflict(
        "Problems.VersionMismatch",
        $"The problem '{problemId}' was changed by someone else since you loaded it; reload it and apply your edits again");

    public static Error DraftExists(string slug, Guid draftId) => Error.Conflict(
        "Problems.DraftExists",
        $"The published problem '{slug}' already has a draft copy ('{draftId}'); edit that draft instead");

    /// <summary>Publish on a problem that is live already: its edits are published through its draft copy.</summary>
    public static Error AlreadyPublished(string slug) => Error.Conflict(
        "Problems.AlreadyPublished",
        $"The problem '{slug}' is already published; publish its draft copy to release edits");

    public static Error NoTests(string slug) => Error.Conflict(
        "Problems.NoTests",
        $"The problem '{slug}' has no tests to validate");

    /// <summary>The first visible test is the example learners see.</summary>
    public static Error NoVisibleTest(string slug) => Error.Conflict(
        "Problems.NoVisibleTest",
        $"The problem '{slug}' needs at least one visible test (shown as the example) before it can be published");

    public static Error NoValidation(Guid problemId) => Error.NotFound(
        "Problems.NoValidation",
        $"The problem '{problemId}' has not been validated yet");

    /// <summary>Publish without a passing validation of the draft exactly as it is now (guide 09).</summary>
    public static Error NotValidated(string slug, string reason) => Error.Conflict(
        "Problems.NotValidated",
        $"The problem '{slug}' can't be published: {reason}. Run Validate on the current draft first");

    /// <summary>An imported <c>problem.yaml</c> that isn't readable or breaks a content rule (3A.5); the detail says which.</summary>
    public static Error InvalidYaml(string detail) => Error.Problem(
        "Problems.InvalidYaml",
        detail);

    public static Error CannotDelete(string slug, ProblemStatus status) => Error.Conflict(
        "Problems.CannotDelete",
        $"The problem '{slug}' is {status}; only drafts can be deleted (archive a published problem)");
}
