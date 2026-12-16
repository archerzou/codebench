using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class DeleteProblemHandlerTests : BaseHandlerTest
{
    private static Task<Result> HandleAsync(ApplicationDbContext db, Guid id) =>
        new DeleteProblem.Handler(db).Handle(new DeleteProblem.Command(id), CancellationToken.None);

    [Fact]
    public async Task Handle_Should_DeleteTheDraft_When_Unpublished()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft);

        (await HandleAsync(db, draft.Id)).IsSuccess.ShouldBeTrue();

        (await db.Problems.AnyAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task Handle_Should_DiscardTheCopyAndKeepTheOriginal_When_DraftCopy()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);
        Problem copy = live.CreateDraftCopy(Content("live"), Now).Value;
        db.Problems.Add(copy);
        await db.SaveChangesAsync();

        (await HandleAsync(db, copy.Id)).IsSuccess.ShouldBeTrue();

        (await db.Problems.AsNoTracking().SingleAsync()).Id.ShouldBe(live.Id);
    }

    [Theory]
    [InlineData(ProblemStatus.Published)]
    [InlineData(ProblemStatus.Archived)]
    public async Task Handle_Should_ReturnCannotDelete_When_EverPublished(ProblemStatus status)
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("kept"), status);

        Result result = await HandleAsync(db, problem.Id);

        result.Error.Code.ShouldBe("Problems.CannotDelete");
        (await db.Problems.CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_IdIsUnknown()
    {
        using ApplicationDbContext db = CreateDbContext();

        (await HandleAsync(db, Guid.NewGuid())).Error.Type.ShouldBe(ErrorType.NotFound);
    }
}
