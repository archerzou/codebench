using Web.Api.Common;
using Web.Api.Features.Problems;

namespace Web.Api.UnitTests.Problems;

public sealed class ProblemTests
{
    private static readonly DateTime CreatedAt = new(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime PublishedAt = CreatedAt.AddHours(1);

    private static ProblemContent Content(string slug = "sum-of-evens") => new()
    {
        Slug = slug,
        Title = "Sum of Evens",
        Track = Track.Algorithms,
        Difficulty = Difficulty.Easy,
        GraderKind = GraderKind.Algorithms,
        IsFree = true,
        Signature = "public long SumOfEvens(int[] nums)",
        StatementMarkdown = "Return the sum of all even numbers.",
        StarterCode = "public class Solution { }",
        ReferenceSolution = "public class Solution { /* reference */ }",
        Tags = ["arrays", "allocations"]
    };

    [Fact]
    public void CreateDraft_Should_StartAsUnpublishedDraft_When_Created()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);

        problem.Status.ShouldBe(ProblemStatus.Draft);
        problem.Version.ShouldBe(0);
        problem.PublishedAt.ShouldBeNull();
        problem.Limits.ShouldBe(ProblemLimits.Default);
        problem.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ProblemCreatedDomainEvent>();
    }

    [Fact]
    public void CreateDraft_Should_NotShareLimitsInstances_When_ContentIsReused()
    {
        ProblemContent content = Content();

        var first = Problem.CreateDraft(content, CreatedAt);
        var second = Problem.CreateDraft(content with { Slug = "other" }, CreatedAt);

        first.Limits.ShouldBe(second.Limits);                                   // same values…
        ReferenceEquals(first.Limits, second.Limits).ShouldBeFalse();           // …never the same owned instance
        ReferenceEquals(ProblemLimits.Default, ProblemLimits.Default).ShouldBeFalse();
    }

    [Fact]
    public void CreateDraft_Should_CopyTags_When_ContentIsReused()
    {
        var tags = new List<string> { "arrays" };
        var problem = Problem.CreateDraft(Content() with { Tags = tags }, CreatedAt);

        tags.Add("mutated-later");

        problem.Tags.ShouldBe(["arrays"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateDraft_Should_Throw_When_SlugIsBlank(string slug)
    {
        Should.Throw<ArgumentException>(() => Problem.CreateDraft(Content(slug), CreatedAt));
    }

    [Fact]
    public void Publish_Should_GoLiveAsVersionOne_When_Draft()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);
        problem.ClearDomainEvents();

        Result result = problem.Publish(PublishedAt);

        result.IsSuccess.ShouldBeTrue();
        problem.Status.ShouldBe(ProblemStatus.Published);
        problem.Version.ShouldBe(1);
        problem.PublishedAt.ShouldBe(PublishedAt);
        problem.DomainEvents.ShouldHaveSingleItem().ShouldBe(new ProblemPublishedDomainEvent(problem.Id, "sum-of-evens", 1));
    }

    [Fact]
    public void Publish_Should_BeNoOp_When_AlreadyPublished()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);
        problem.Publish(PublishedAt);
        problem.ClearDomainEvents();

        Result result = problem.Publish(PublishedAt.AddDays(1));

        result.IsSuccess.ShouldBeTrue();
        problem.Version.ShouldBe(1);
        problem.PublishedAt.ShouldBe(PublishedAt);
        problem.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Publish_Should_ReturnConflict_When_Archived()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);
        problem.Publish(PublishedAt);
        problem.Archive();

        Result result = problem.Publish(PublishedAt.AddDays(1));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Problems.CannotPublishArchived");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        problem.Status.ShouldBe(ProblemStatus.Archived);
        problem.Version.ShouldBe(1);
    }

    [Fact]
    public void Archive_Should_ArchiveAndKeepVersion_When_Published()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);
        problem.Publish(PublishedAt);
        problem.ClearDomainEvents();

        Result result = problem.Archive();

        result.IsSuccess.ShouldBeTrue();
        problem.Status.ShouldBe(ProblemStatus.Archived);
        problem.Version.ShouldBe(1);
        problem.DomainEvents.ShouldHaveSingleItem().ShouldBe(new ProblemArchivedDomainEvent(problem.Id, "sum-of-evens", 1));
    }

    [Fact]
    public void Archive_Should_BeNoOp_When_AlreadyArchived()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);
        problem.Publish(PublishedAt);
        problem.Archive();
        problem.ClearDomainEvents();

        Result result = problem.Archive();

        result.IsSuccess.ShouldBeTrue();
        problem.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Archive_Should_ReturnConflict_When_Draft()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);

        Result result = problem.Archive();

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("Problems.CannotArchiveDraft");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        problem.Status.ShouldBe(ProblemStatus.Draft);
    }

    [Fact]
    public void Update_Should_ReplaceContentIncludingSlug_When_UnpublishedDraft()
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);

        Result result = problem.Update(Content("sum-of-odds") with { Title = "Sum of Odds", Limits = new ProblemLimits(5, 128) });

        result.IsSuccess.ShouldBeTrue();
        problem.Slug.ShouldBe("sum-of-odds");
        problem.Title.ShouldBe("Sum of Odds");
        problem.Limits.ShouldBe(new ProblemLimits(5, 128));
        problem.Status.ShouldBe(ProblemStatus.Draft);
    }

    [Theory]
    [InlineData(ProblemStatus.Published)]
    [InlineData(ProblemStatus.Archived)]
    public void Update_Should_ReturnConflictAndKeepContent_When_NotADraft(ProblemStatus status)
    {
        // DM-08: published content never changes in place; archived content is frozen.
        var problem = Problem.CreateDraft(Content(), CreatedAt);
        problem.Publish(PublishedAt);
        if (status == ProblemStatus.Archived)
        {
            problem.Archive();
        }

        Result result = problem.Update(Content() with { Title = "Changed" });

        result.Error.Code.ShouldBe("Problems.NotEditable");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        problem.Title.ShouldBe("Sum of Evens");
    }

    [Fact]
    public void CreateDraftCopy_Should_CopyContentIntoALinkedDraft_When_Published()
    {
        var published = Problem.CreateDraft(Content(), CreatedAt);
        published.Publish(PublishedAt);

        Result<Problem> result = published.CreateDraftCopy(Content() with { Title = "Sum of Evens, revised" }, PublishedAt.AddDays(1));

        Problem copy = result.Value;
        copy.Id.ShouldNotBe(published.Id);
        copy.DraftOfProblemId.ShouldBe(published.Id);
        copy.Status.ShouldBe(ProblemStatus.Draft);
        copy.Version.ShouldBe(0);
        copy.Slug.ShouldBe(published.Slug);
        copy.Title.ShouldBe("Sum of Evens, revised");
        copy.ReferenceSolution.ShouldBe(published.ReferenceSolution);
        copy.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ProblemCreatedDomainEvent>().ProblemId.ShouldBe(copy.Id);
        published.Title.ShouldBe("Sum of Evens");      // the live version is untouched
        published.Version.ShouldBe(1);
    }

    [Fact]
    public void CreateDraftCopy_Should_RefuseASlugChange_When_Published()
    {
        var published = Problem.CreateDraft(Content(), CreatedAt);
        published.Publish(PublishedAt);

        Result<Problem> result = published.CreateDraftCopy(Content("renamed"), PublishedAt);

        result.Error.Code.ShouldBe("Problems.SlugLocked");
        result.Error.Type.ShouldBe(ErrorType.Problem);
    }

    [Fact]
    public void CreateDraftCopy_Should_ReturnConflict_When_NotPublished()
    {
        var draft = Problem.CreateDraft(Content(), CreatedAt);

        draft.CreateDraftCopy(Content(), CreatedAt).Error.Code.ShouldBe("Problems.NotEditable");
    }

    [Fact]
    public void Update_Should_KeepTheSlug_When_DraftCopy()
    {
        var published = Problem.CreateDraft(Content(), CreatedAt);
        published.Publish(PublishedAt);
        Problem copy = published.CreateDraftCopy(Content(), PublishedAt).Value;

        copy.Update(Content() with { Title = "Edited again" }).IsSuccess.ShouldBeTrue();
        Result renamed = copy.Update(Content("renamed"));

        renamed.Error.Code.ShouldBe("Problems.SlugLocked");
        copy.Slug.ShouldBe("sum-of-evens");
        copy.Title.ShouldBe("Edited again");
    }

    [Fact]
    public void PublishDraftCopy_Should_ReleaseTheCopysContentAsTheNextVersion_When_OriginalIsLive()
    {
        var original = Problem.CreateDraft(Content(), CreatedAt);
        original.Publish(PublishedAt);
        Problem copy = original.CreateDraftCopy(Content() with { Title = "Sum of Evens, v2", Limits = new ProblemLimits(5, 128) }, PublishedAt).Value;
        original.ClearDomainEvents();

        Result result = original.PublishDraftCopy(copy, PublishedAt.AddDays(1));

        result.IsSuccess.ShouldBeTrue();
        (original.Title, original.Limits, original.Version, original.PublishedAt, original.Status)
            .ShouldBe(("Sum of Evens, v2", new ProblemLimits(5, 128), 2, (DateTime?)PublishedAt.AddDays(1), ProblemStatus.Published));
        original.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<ProblemPublishedDomainEvent>().Version.ShouldBe(2);
    }

    [Fact]
    public void PublishDraftCopy_Should_ReturnConflict_When_OriginalWasArchived()
    {
        var original = Problem.CreateDraft(Content(), CreatedAt);
        original.Publish(PublishedAt);
        Problem copy = original.CreateDraftCopy(Content(), PublishedAt).Value;
        original.Archive();

        original.PublishDraftCopy(copy, PublishedAt).Error.Code.ShouldBe("Problems.CannotPublishArchived");
        original.Version.ShouldBe(1);
    }

    [Fact]
    public void PublishDraftCopy_Should_Throw_When_NotItsCopy()
    {
        var original = Problem.CreateDraft(Content(), CreatedAt);
        original.Publish(PublishedAt);
        var stranger = Problem.CreateDraft(Content("other"), CreatedAt);

        Should.Throw<ArgumentException>(() => original.PublishDraftCopy(stranger, PublishedAt));
    }

    [Fact]
    public void ToContent_Should_RoundTrip_When_AppliedToANewDraft()
    {
        ProblemContent content = Content() with { Limits = new ProblemLimits(7, 512), SortOrder = 3, PlanRulesJson = "[]" };

        ProblemContent roundTrip = Problem.CreateDraft(content, CreatedAt).ToContent();

        // Tags element by element (the compiler's read-only collection compares by reference); the rest as a record.
        roundTrip.Tags.ShouldBe(content.Tags);
        (roundTrip with { Tags = content.Tags }).ShouldBe(content);
    }

    [Theory]
    [InlineData(ProblemStatus.Draft, true)]
    [InlineData(ProblemStatus.Published, false)]
    [InlineData(ProblemStatus.Archived, false)]
    public void EnsureDeletable_Should_AllowOnlyDrafts_When_Called(ProblemStatus status, bool deletable)
    {
        var problem = Problem.CreateDraft(Content(), CreatedAt);
        if (status != ProblemStatus.Draft)
        {
            problem.Publish(PublishedAt);
        }

        if (status == ProblemStatus.Archived)
        {
            problem.Archive();
        }

        Result result = problem.EnsureDeletable();

        result.IsSuccess.ShouldBe(deletable);
        if (!deletable)
        {
            result.Error.Code.ShouldBe("Problems.CannotDelete");
        }
    }
}
