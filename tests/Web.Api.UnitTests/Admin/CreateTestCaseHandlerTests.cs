using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class CreateTestCaseHandlerTests : BaseHandlerTest
{
    private static Task<Result<CreateTestCase.Response>> HandleAsync(ApplicationDbContext db, Guid problemId, TestCaseContent content) =>
        new CreateTestCase.Handler(db).Handle(new CreateTestCase.Command(problemId, content), CancellationToken.None);

    [Fact]
    public async Task Handle_Should_AppendAfterTheLastTest_When_Draft()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft, Test("First"), Test("Second"));

        CreateTestCase.Response created = (await HandleAsync(db, draft.Id, Test("Third", hidden: true))).Value;

        created.Order.ShouldBe(2);
        TestCase stored = await db.TestCases.AsNoTracking().SingleAsync(t => t.Id == created.Id);
        (stored.ProblemId, stored.Name, stored.IsHidden).ShouldBe((draft.Id, "Third", true));
    }

    [Fact]
    public async Task Handle_Should_StartAtZero_When_DraftHasNoTests()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("empty"), ProblemStatus.Draft);

        (await HandleAsync(db, draft.Id, Test("Only"))).Value.Order.ShouldBe(0);
    }

    [Theory]
    [InlineData(ProblemStatus.Published)]
    [InlineData(ProblemStatus.Archived)]
    public async Task Handle_Should_ReturnNotEditable_When_NotADraft(ProblemStatus status)
    {
        // DM-08: a Published problem's tests change through its draft copy.
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("kept"), status);

        Result<CreateTestCase.Response> result = await HandleAsync(db, problem.Id, Test("New"));

        result.Error.Code.ShouldBe("Problems.NotEditable");
        (await db.TestCases.AnyAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task Handle_Should_ReturnNameTaken_When_NameIsUsed()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft, Test("Example"));

        Result<CreateTestCase.Response> result = await HandleAsync(db, draft.Id, Test("Example"));

        result.Error.Code.ShouldBe("TestCases.NameTaken");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_ProblemIsUnknown()
    {
        using ApplicationDbContext db = CreateDbContext();

        (await HandleAsync(db, Guid.NewGuid(), Test("New"))).Error.Code.ShouldBe("Problems.NotFound");
    }
}
