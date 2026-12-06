using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Common;

/// <summary>Paging arithmetic is overflow-safe: a huge page number is an empty page, never a negative offset.</summary>
public sealed class PagedListTests : BaseHandlerTest
{
    private static async Task<ApplicationDbContext> ThreeProblemsAsync()
    {
        ApplicationDbContext db = CreateDbContext();
        foreach (string slug in new[] { "a-one", "b-two", "c-three" })
        {
            await AddAsync(db, Content(slug));
        }

        return db;
    }

    private static IQueryable<string> Slugs(ApplicationDbContext db) => db.Problems.OrderBy(p => p.Slug).Select(p => p.Slug);

    [Fact]
    public async Task CreateAsync_Should_ReturnTheRequestedPage_When_InRange()
    {
        using ApplicationDbContext db = await ThreeProblemsAsync();

        PagedList<string> page = await PagedList<string>.CreateAsync(Slugs(db), 2, 2);

        page.Items.ShouldBe(["c-three"]);
        page.TotalCount.ShouldBe(3);
        page.HasPreviousPage.ShouldBeTrue();
        page.HasNextPage.ShouldBeFalse();
    }

    [Theory]
    [InlineData(int.MaxValue, 20)]
    [InlineData(int.MaxValue, 100)]
    [InlineData(107_374_183, 20)]   // (page - 1) * 20 just past int.MaxValue
    public async Task CreateAsync_Should_ReturnAnEmptyPage_When_OffsetIsBeyondIntRange(int pageNumber, int pageSize)
    {
        using ApplicationDbContext db = await ThreeProblemsAsync();

        PagedList<string> page = await PagedList<string>.CreateAsync(Slugs(db), pageNumber, pageSize);

        page.Items.ShouldBeEmpty();
        page.TotalCount.ShouldBe(3);
        page.HasNextPage.ShouldBeFalse();   // Page * PageSize must not wrap negative either
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    public async Task CreateAsync_Should_Throw_When_PageOrSizeIsBelowOne(int pageNumber, int pageSize)
    {
        using ApplicationDbContext db = await ThreeProblemsAsync();

        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => PagedList<string>.CreateAsync(Slugs(db), pageNumber, pageSize));
    }
}
