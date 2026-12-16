using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class CreateProblemHandlerTests : BaseHandlerTest
{
    private static Task<Result<CreateProblem.Response>> HandleAsync(ApplicationDbContext db, ProblemContent content)
    {
        IDateTimeProvider clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns(Now);
        return new CreateProblem.Handler(db, clock).Handle(new CreateProblem.Command(content), CancellationToken.None);
    }

    [Fact]
    public async Task Handle_Should_CreateAnUnpublishedDraft_When_SlugIsFree()
    {
        using ApplicationDbContext db = CreateDbContext();

        CreateProblem.Response created = (await HandleAsync(db, Content("new-one"))).Value;

        Problem stored = await db.Problems.SingleAsync(p => p.Id == created.Id);
        (stored.Status, stored.Version, stored.Slug, stored.CreatedAt).ShouldBe((ProblemStatus.Draft, 0, "new-one", Now));
        created.ETag.ShouldStartWith("\"");
    }

    [Fact]
    public async Task Handle_Should_ReturnSlugTaken_When_AnotherProblemUsesTheSlug()
    {
        using ApplicationDbContext db = CreateDbContext();
        await AddAsync(db, Content("taken"), ProblemStatus.Archived);

        Result<CreateProblem.Response> result = await HandleAsync(db, Content("taken"));

        result.Error.Code.ShouldBe("Problems.SlugTaken");
        result.Error.Type.ShouldBe(ErrorType.Conflict);
        (await db.Problems.CountAsync()).ShouldBe(1);
    }
}
