using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class UpdateTestCaseHandlerTests : BaseHandlerTest
{
    private static Task<Result<UpdateTestCase.Response>> HandleAsync(ApplicationDbContext db, Guid problemId, Guid testId, TestCaseContent content) =>
        new UpdateTestCase.Handler(db).Handle(new UpdateTestCase.Command(problemId, testId, content), CancellationToken.None);

    private static Task<Guid> TestIdAsync(ApplicationDbContext db, Guid problemId, string name) =>
        db.TestCases.Where(t => t.ProblemId == problemId && t.Name == name).Select(t => t.Id).SingleAsync();

    [Fact]
    public async Task Handle_Should_ReplaceContentAndKeepPosition_When_Draft()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft, Test("First"), Test("Second"));
        Guid id = await TestIdAsync(db, draft.Id, "Second");

        UpdateTestCase.Response saved = (await HandleAsync(db, draft.Id, id, Test("Renamed", hidden: true, args: "[[9]]", expected: "9"))).Value;

        saved.Order.ShouldBe(1);
        TestCase stored = await db.TestCases.AsNoTracking().SingleAsync(t => t.Id == id);
        (stored.Name, stored.IsHidden, stored.ArgsJson, stored.Order).ShouldBe(("Renamed", true, "[[9]]", 1));
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_TestBelongsToAnotherProblem()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft);
        Problem other = await AddAsync(db, Content("other"), ProblemStatus.Draft, Test("Theirs"));
        Guid foreign = await TestIdAsync(db, other.Id, "Theirs");

        Result<UpdateTestCase.Response> result = await HandleAsync(db, draft.Id, foreign, Test("Mine"));

        result.Error.Code.ShouldBe("TestCases.NotFound");
        (await db.TestCases.AsNoTracking().SingleAsync(t => t.Id == foreign)).Name.ShouldBe("Theirs");
    }

    [Fact]
    public async Task Handle_Should_ReturnNameTaken_When_RenamedToAnotherTestsName()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft, Test("First"), Test("Second"));

        Result<UpdateTestCase.Response> result = await HandleAsync(db, draft.Id, await TestIdAsync(db, draft.Id, "Second"), Test("First"));

        result.Error.Code.ShouldBe("TestCases.NameTaken");
    }

    [Fact]
    public async Task Handle_Should_ReturnNotEditable_When_Published()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published, Test("Example"));

        Result<UpdateTestCase.Response> result = await HandleAsync(db, live.Id, await TestIdAsync(db, live.Id, "Example"), Test("Example"));

        result.Error.Code.ShouldBe("Problems.NotEditable");
    }
}
