using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

/// <summary>
/// Handler logic. The in-memory provider keeps <c>xmin</c> at 0, so the tokens here are 0 (current) and 1 (stale); the
/// real token and the save-time race are covered against Postgres in <c>IntegrationTests/Admin/UpdateProblemTests</c>.
/// </summary>
public sealed class UpdateProblemHandlerTests : BaseHandlerTest
{
    private const uint Current = 0;
    private const uint Stale = 1;

    private static Task<Result<UpdateProblem.Response>> HandleAsync(
        ApplicationDbContext db, Guid id, ProblemContent content, uint expected = Current)
    {
        IDateTimeProvider clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns(Now);
        return new UpdateProblem.Handler(db, clock).Handle(new UpdateProblem.Command(id, expected, content), CancellationToken.None);
    }

    [Fact]
    public async Task Handle_Should_EditInPlace_When_Draft()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft);

        UpdateProblem.Response saved = (await HandleAsync(db, draft.Id, Content("draft-renamed") with { Title = "New title" })).Value;

        saved.Id.ShouldBe(draft.Id);
        saved.DraftOfProblemId.ShouldBeNull();
        Problem stored = await db.Problems.SingleAsync();
        (stored.Slug, stored.Title).ShouldBe(("draft-renamed", "New title"));
    }

    [Fact]
    public async Task Handle_Should_ReturnVersionMismatchAndKeepContent_When_IfMatchIsStale()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft);

        Result<UpdateProblem.Response> result = await HandleAsync(db, draft.Id, Content("draft") with { Title = "Lost?" }, Stale);

        result.Error.Code.ShouldBe("Problems.VersionMismatch");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        (await db.Problems.AsNoTracking().SingleAsync()).Title.ShouldBe("Title draft");
    }

    [Fact]
    public async Task Handle_Should_CreateADraftCopyWithTheTests_When_Published()
    {
        // DM-08: the live version (content and tests) stays exactly as learners see it.
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published, Test("Example"), Test("Secret", hidden: true));

        UpdateProblem.Response saved = (await HandleAsync(db, live.Id, Content("live") with { Title = "Revised" })).Value;

        saved.Id.ShouldNotBe(live.Id);
        saved.DraftOfProblemId.ShouldBe(live.Id);
        Problem copy = await db.Problems.AsNoTracking().SingleAsync(p => p.Id == saved.Id);
        (copy.Status, copy.Title, copy.DraftOfProblemId).ShouldBe((ProblemStatus.Draft, "Revised", (Guid?)live.Id));
        (await db.Problems.AsNoTracking().SingleAsync(p => p.Id == live.Id)).Title.ShouldBe("Title live");

        List<TestCase> tests = await db.TestCases.AsNoTracking().ToListAsync();
        tests.Where(t => t.ProblemId == copy.Id).Select(t => (t.Name, t.IsHidden))
            .ShouldBe([("Example", false), ("Secret", true)], ignoreOrder: true);
        tests.Count(t => t.ProblemId == live.Id).ShouldBe(2);
    }

    [Fact]
    public async Task Handle_Should_ReturnDraftExists_When_PublishedProblemAlreadyHasACopy()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);
        Guid copyId = (await HandleAsync(db, live.Id, Content("live"))).Value.Id;

        Result<UpdateProblem.Response> second = await HandleAsync(db, live.Id, Content("live") with { Title = "Again" });

        second.Error.Code.ShouldBe("Problems.DraftExists");
        second.Error.Description.ShouldContain(copyId.ToString());
    }

    [Fact]
    public async Task Handle_Should_RefuseASlugChange_When_Published()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);

        Result<UpdateProblem.Response> result = await HandleAsync(db, live.Id, Content("renamed"));

        result.Error.Code.ShouldBe("Problems.SlugLocked");
        (await db.Problems.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Handle_Should_ReturnSlugTaken_When_DraftIsRenamedToAnExistingSlug()
    {
        using ApplicationDbContext db = CreateDbContext();
        await AddAsync(db, Content("taken"), ProblemStatus.Published);
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft);

        Result<UpdateProblem.Response> result = await HandleAsync(db, draft.Id, Content("taken"));

        result.Error.Code.ShouldBe("Problems.SlugTaken");
    }

    [Fact]
    public async Task Handle_Should_ReportTheLifecycleGuardBeforeSlugTaken_When_RenamedToATakenSlug()
    {
        // PR #61 review: domain guards first. An archived problem is NotEditable; a draft copy's rename is SlugLocked —
        // even when the new slug is also taken.
        using ApplicationDbContext db = CreateDbContext();
        await AddAsync(db, Content("taken"), ProblemStatus.Draft);
        Problem archived = await AddAsync(db, Content("gone"), ProblemStatus.Archived);
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);
        Problem copy = live.CreateDraftCopy(Content("live"), Now).Value;
        db.Problems.Add(copy);
        await db.SaveChangesAsync();

        (await HandleAsync(db, archived.Id, Content("taken"))).Error.Code.ShouldBe("Problems.NotEditable");
        (await HandleAsync(db, copy.Id, Content("taken"))).Error.Code.ShouldBe("Problems.SlugLocked");
    }

    [Fact]
    public async Task Handle_Should_ReturnNotEditable_When_Archived()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem archived = await AddAsync(db, Content("gone"), ProblemStatus.Archived);

        (await HandleAsync(db, archived.Id, Content("gone"))).Error.Code.ShouldBe("Problems.NotEditable");
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_IdIsUnknown()
    {
        using ApplicationDbContext db = CreateDbContext();

        (await HandleAsync(db, Guid.NewGuid(), Content("x"))).Error.Type.ShouldBe(ErrorType.NotFound);
    }
}
