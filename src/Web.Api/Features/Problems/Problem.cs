using Web.Api.Common;

namespace Web.Api.Features.Problems;

/// <summary>
/// A practice problem. Lifecycle <c>Draft → Published → Archived</c> with guarded, idempotent transitions
/// (DM-02). <see cref="Version"/> counts publishes: 0 while never published, 1 after the first publish;
/// submissions record the version they ran against and bundles are keyed <c>{slug}/v{version}</c>.
/// Optimistic concurrency uses Postgres <c>xmin</c>, mapped as a shadow property (DM-07).
/// </summary>
public sealed class Problem : Entity
{
    private Problem()
    {
    }

    public Guid Id { get; private set; }

    public string Slug { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public Track Track { get; private set; }

    public Difficulty Difficulty { get; private set; }

    public GraderKind GraderKind { get; private set; }

    public bool IsFree { get; private set; }

    public ProblemStatus Status { get; private set; }

    public int Version { get; private set; }

    public string Signature { get; private set; } = string.Empty;

    public string StatementMarkdown { get; private set; } = string.Empty;

    public string StarterCode { get; private set; } = string.Empty;

    public string ReferenceSolution { get; private set; } = string.Empty;

    public ProblemLimits Limits { get; private set; } = ProblemLimits.Default;

    public IReadOnlyList<string> Tags { get; private set; } = [];

    public int SortOrder { get; private set; }

    public string? Schema { get; private set; }

    public string? SeedSql { get; private set; }

    public string? Model { get; private set; }

    public string? PlanRulesJson { get; private set; }

    public string? MetricsJson { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? PublishedAt { get; private set; }

    /// <summary>
    /// Set only on the <b>draft copy</b> of a Published problem (DM-08): the problem it replaces when published (3A.4).
    /// A copy shares its original's slug (the unique slug index covers originals only) and is never visible to
    /// learners: every learner path and the bundle publisher read Published problems only.
    /// </summary>
    public Guid? DraftOfProblemId { get; private set; }

    public static Problem CreateDraft(ProblemContent content, DateTime createdAt)
    {
        var problem = new Problem
        {
            Id = Guid.CreateVersion7(),
            Status = ProblemStatus.Draft,
            Version = 0,
            CreatedAt = createdAt
        };
        problem.Apply(content);
        problem.Raise(new ProblemCreatedDomainEvent(problem.Id, problem.Slug));

        return problem;
    }

    /// <summary>
    /// Draft → Published, incrementing <see cref="Version"/>. Publishing an already Published problem is a
    /// no-op (idempotent); an Archived problem cannot be republished.
    /// </summary>
    public Result Publish(DateTime publishedAt)
    {
        if (Status == ProblemStatus.Published)
        {
            return Result.Success();
        }

        if (Status == ProblemStatus.Archived)
        {
            return Result.Failure(ProblemErrors.CannotPublishArchived(Slug));
        }

        Status = ProblemStatus.Published;
        Version++;
        PublishedAt = publishedAt;
        Raise(new ProblemPublishedDomainEvent(Id, Slug, Version));

        return Result.Success();
    }

    /// <summary>Published → Archived. Idempotent; Drafts are deleted, not archived.</summary>
    public Result Archive()
    {
        if (Status == ProblemStatus.Archived)
        {
            return Result.Success();
        }

        if (Status == ProblemStatus.Draft)
        {
            return Result.Failure(ProblemErrors.CannotArchiveDraft(Slug));
        }

        Status = ProblemStatus.Archived;
        Raise(new ProblemArchivedDomainEvent(Id, Slug, Version));

        return Result.Success();
    }

    /// <summary>
    /// Replaces the content of a Draft (an unpublished problem or a draft copy). Published content never changes in
    /// place (DM-08: edit its draft copy); Archived content is frozen. A draft copy keeps its original's slug.
    /// </summary>
    public Result Update(ProblemContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (Status != ProblemStatus.Draft)
        {
            return Result.Failure(ProblemErrors.NotEditable(Slug, Status));
        }

        if (DraftOfProblemId is not null && !string.Equals(content.Slug, Slug, StringComparison.Ordinal))
        {
            return Result.Failure(ProblemErrors.SlugLocked(Slug));
        }

        Apply(content);
        return Result.Success();
    }

    /// <summary>
    /// The draft copy that carries edits of this Published problem (DM-08) until it is published over it (3A.4). The
    /// caller copies the tests (<see cref="TestCase.CopyTo"/>); the slug can't change once published.
    /// </summary>
    public Result<Problem> CreateDraftCopy(ProblemContent content, DateTime createdAt)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (Status != ProblemStatus.Published)
        {
            return Result.Failure<Problem>(ProblemErrors.NotEditable(Slug, Status));
        }

        if (!string.Equals(content.Slug, Slug, StringComparison.Ordinal))
        {
            return Result.Failure<Problem>(ProblemErrors.SlugLocked(Slug));
        }

        var copy = new Problem
        {
            Id = Guid.CreateVersion7(),
            Status = ProblemStatus.Draft,
            Version = 0,
            CreatedAt = createdAt,
            DraftOfProblemId = Id
        };
        copy.Apply(content);
        copy.Raise(new ProblemCreatedDomainEvent(copy.Id, copy.Slug));

        return copy;
    }

    /// <summary>
    /// Publishes a draft copy (DM-08, 3A.4) onto this, its Published original: the copy's content replaces this one's,
    /// <see cref="Version"/> + 1, published now. Same id and slug, so learners' links, progress and earlier submissions
    /// (which keep the version they ran against) stay attached. The caller moves the copy's tests over and deletes the copy.
    /// </summary>
    public Result PublishDraftCopy(Problem copy, DateTime publishedAt)
    {
        ArgumentNullException.ThrowIfNull(copy);
        if (copy.DraftOfProblemId != Id || copy.Status != ProblemStatus.Draft)
        {
            throw new ArgumentException($"'{copy.Id}' is not a draft copy of '{Id}'.", nameof(copy));
        }

        if (Status != ProblemStatus.Published)
        {
            return Result.Failure(Status == ProblemStatus.Archived
                ? ProblemErrors.CannotPublishArchived(Slug)
                : ProblemErrors.NotEditable(Slug, Status));
        }

        Apply(copy.ToContent());
        Version++;
        PublishedAt = publishedAt;
        Raise(new ProblemPublishedDomainEvent(Id, Slug, Version));

        return Result.Success();
    }

    /// <summary>The editable content, as an author sends it (the inverse of <see cref="Apply"/>).</summary>
    public ProblemContent ToContent() => new()
    {
        Slug = Slug,
        Title = Title,
        Track = Track,
        Difficulty = Difficulty,
        GraderKind = GraderKind,
        IsFree = IsFree,
        Signature = Signature,
        StatementMarkdown = StatementMarkdown,
        StarterCode = StarterCode,
        ReferenceSolution = ReferenceSolution,
        Limits = Limits with { },
        Tags = [.. Tags],
        SortOrder = SortOrder,
        Schema = Schema,
        SeedSql = SeedSql,
        Model = Model,
        PlanRulesJson = PlanRulesJson,
        MetricsJson = MetricsJson
    };

    /// <summary>Only Drafts are deleted (an unpublished problem, or a draft copy = discarding the edits); Published ones are archived.</summary>
    public Result EnsureDeletable() =>
        Status == ProblemStatus.Draft ? Result.Success() : Result.Failure(ProblemErrors.CannotDelete(Slug, Status));

    private void Apply(ProblemContent content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content.Slug);
        ArgumentException.ThrowIfNullOrWhiteSpace(content.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(content.Signature);

        Slug = content.Slug;
        Title = content.Title;
        Track = content.Track;
        Difficulty = content.Difficulty;
        GraderKind = content.GraderKind;
        IsFree = content.IsFree;
        Signature = content.Signature;
        StatementMarkdown = content.StatementMarkdown;
        StarterCode = content.StarterCode;
        ReferenceSolution = content.ReferenceSolution;
        Limits = content.Limits with { };   // own copy: owned types are tracked by identity (see ProblemLimits.Default)
        Tags = [.. content.Tags];
        SortOrder = content.SortOrder;
        Schema = content.Schema;
        SeedSql = content.SeedSql;
        Model = content.Model;
        PlanRulesJson = content.PlanRulesJson;
        MetricsJson = content.MetricsJson;
    }
}
