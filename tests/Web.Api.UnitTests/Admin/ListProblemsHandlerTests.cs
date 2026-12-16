using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class ListProblemsHandlerTests : BaseHandlerTest
{
    private static async Task<PagedList<ListProblems.Response>> HandleAsync(ApplicationDbContext db, ListProblems.Query query) =>
        (await new ListProblems.Handler(db).Handle(query, CancellationToken.None)).Value;

    [Fact]
    public async Task Handle_Should_ListEveryStatusWithTestCounts_When_Unfiltered()
    {
        using ApplicationDbContext db = CreateDbContext();
        await AddAsync(db, Content("a-draft", sortOrder: 1), ProblemStatus.Draft);
        await AddAsync(db, Content("b-live", sortOrder: 2), ProblemStatus.Published, Test("Example"), Test("Secret", hidden: true));
        await AddAsync(db, Content("c-gone", sortOrder: 3), ProblemStatus.Archived);

        PagedList<ListProblems.Response> page = await HandleAsync(db, new ListProblems.Query());

        page.Items.Select(p => (p.Slug, p.Status)).ShouldBe(
            [("a-draft", ProblemStatus.Draft), ("b-live", ProblemStatus.Published), ("c-gone", ProblemStatus.Archived)]);
        ListProblems.Response live = page.Items[1];
        (live.Version, live.TestCount, live.HiddenTestCount, live.DraftId).ShouldBe((1, 2, 1, (Guid?)null));
    }

    [Fact]
    public async Task Handle_Should_ShowTheDraftCopyOnItsOriginal_When_PublishedProblemHasUnpublishedEdits()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);
        Problem copy = live.CreateDraftCopy(Content("live") with { Title = "Edited" }, Now).Value;
        db.Problems.Add(copy);
        await db.SaveChangesAsync();

        PagedList<ListProblems.Response> page = await HandleAsync(db, new ListProblems.Query());

        ListProblems.Response row = page.Items.ShouldHaveSingleItem();   // the copy is not a row of its own
        row.Id.ShouldBe(live.Id);
        row.DraftId.ShouldBe(copy.Id);
    }

    [Fact]
    public async Task Handle_Should_Filter_When_StatusTrackAndSearchAreGiven()
    {
        using ApplicationDbContext db = CreateDbContext();
        await AddAsync(db, Content("sum-of-evens", tags: ["arrays"]), ProblemStatus.Draft);
        await AddAsync(db, Content("sum-of-odds"), ProblemStatus.Published);
        await AddAsync(db, Content("orders-sql", track: Track.Database), ProblemStatus.Draft);

        (await HandleAsync(db, new ListProblems.Query(Status: ProblemStatus.Draft))).Items.Select(p => p.Slug)
            .ShouldBe(["orders-sql", "sum-of-evens"], ignoreOrder: true);
        (await HandleAsync(db, new ListProblems.Query(Track: Track.Database))).Items.ShouldHaveSingleItem().Slug.ShouldBe("orders-sql");
        (await HandleAsync(db, new ListProblems.Query(Q: "  SUM-OF "))).Items.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Handle_Should_ClampThePage_When_SizeIsOutOfRange()
    {
        using ApplicationDbContext db = CreateDbContext();
        for (int i = 0; i < 3; i++)
        {
            await AddAsync(db, Content($"p-{i}", sortOrder: i), ProblemStatus.Draft);
        }

        PagedList<ListProblems.Response> page = await HandleAsync(db, new ListProblems.Query(Page: 0, PageSize: 0));

        (page.Page, page.PageSize, page.TotalCount, page.Items.Count).ShouldBe((1, 1, 3, 1));
    }
}
