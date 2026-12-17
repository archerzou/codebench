using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class DeleteTestCaseHandlerTests : BaseHandlerTest
{
    private static Task<Result> HandleAsync(ApplicationDbContext db, Guid problemId, Guid testId) =>
        new DeleteTestCase.Handler(db).Handle(new DeleteTestCase.Command(problemId, testId), CancellationToken.None);

    [Fact]
    public async Task Handle_Should_RemoveOnlyThatTest_When_Draft()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft, Test("Keep"), Test("Drop"));
        Guid drop = await db.TestCases.Where(t => t.Name == "Drop").Select(t => t.Id).SingleAsync();

        (await HandleAsync(db, draft.Id, drop)).IsSuccess.ShouldBeTrue();

        (await db.TestCases.AsNoTracking().SingleAsync()).Name.ShouldBe("Keep");
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_TestIsUnknownOrForeign()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft);
        await AddAsync(db, Content("other"), ProblemStatus.Draft, Test("Theirs"));
        Guid foreign = await db.TestCases.Select(t => t.Id).SingleAsync();

        (await HandleAsync(db, draft.Id, foreign)).Error.Code.ShouldBe("TestCases.NotFound");
        (await HandleAsync(db, draft.Id, Guid.NewGuid())).Error.Code.ShouldBe("TestCases.NotFound");
        (await db.TestCases.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Handle_Should_ReturnNotEditable_When_Published()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published, Test("Example"));
        Guid id = await db.TestCases.Select(t => t.Id).SingleAsync();

        (await HandleAsync(db, live.Id, id)).Error.Code.ShouldBe("Problems.NotEditable");
        (await db.TestCases.CountAsync()).ShouldBe(1);
    }
}
