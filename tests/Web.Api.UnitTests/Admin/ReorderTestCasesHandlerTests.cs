using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class ReorderTestCasesHandlerTests : BaseHandlerTest
{
    private static Task<Result> HandleAsync(ApplicationDbContext db, Guid problemId, IReadOnlyList<Guid> ids) =>
        new ReorderTestCases.Handler(db).Handle(new ReorderTestCases.Command(problemId, ids), CancellationToken.None);

    private static async Task<(Problem Draft, Guid A, Guid B, Guid C)> DraftWithThreeTestsAsync(ApplicationDbContext db)
    {
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft, Test("A"), Test("B"), Test("C"));
        Dictionary<string, Guid> ids = await db.TestCases.ToDictionaryAsync(t => t.Name, t => t.Id);
        return (draft, ids["A"], ids["B"], ids["C"]);
    }

    [Fact]
    public async Task Handle_Should_NumberTestsInTheGivenOrder_When_ListIsComplete()
    {
        using ApplicationDbContext db = CreateDbContext();
        (Problem draft, Guid a, Guid b, Guid c) = await DraftWithThreeTestsAsync(db);

        (await HandleAsync(db, draft.Id, [c, a, b])).IsSuccess.ShouldBeTrue();

        (await db.TestCases.AsNoTracking().OrderBy(t => t.Order).Select(t => new { t.Name, t.Order }).ToListAsync())
            .Select(t => (t.Name, t.Order)).ShouldBe([("C", 0), ("A", 1), ("B", 2)]);
    }

    [Fact]
    public async Task Handle_Should_ReturnOrderMismatchAndChangeNothing_When_ListIsStale()
    {
        using ApplicationDbContext db = CreateDbContext();
        (Problem draft, Guid a, Guid b, Guid c) = await DraftWithThreeTestsAsync(db);

        (await HandleAsync(db, draft.Id, [b, a])).Error.Code.ShouldBe("TestCases.OrderMismatch");               // one missing
        (await HandleAsync(db, draft.Id, [c, b, Guid.NewGuid()])).Error.Code.ShouldBe("TestCases.OrderMismatch");   // a foreign id

        (await db.TestCases.AsNoTracking().OrderBy(t => t.Order).Select(t => t.Name).ToListAsync()).ShouldBe(["A", "B", "C"]);
    }

    [Fact]
    public async Task Handle_Should_ReturnNotEditable_When_Published()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published, Test("Only"));
        Guid id = await db.TestCases.Select(t => t.Id).SingleAsync();

        (await HandleAsync(db, live.Id, [id])).Error.Code.ShouldBe("Problems.NotEditable");
    }
}
