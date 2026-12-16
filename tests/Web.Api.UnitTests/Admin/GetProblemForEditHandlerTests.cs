using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class GetProblemForEditHandlerTests : BaseHandlerTest
{
    private static Task<Result<GetProblemForEdit.Response>> HandleAsync(ApplicationDbContext db, Guid id) =>
        new GetProblemForEdit.Handler(db).Handle(new GetProblemForEdit.Query(id), CancellationToken.None);

    [Fact]
    public async Task Handle_Should_ReturnHiddenTestsAndReference_When_ProblemExists()
    {
        // Admin routes are QY-04's only exception: the editor needs everything.
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"), ProblemStatus.Published,
            Test("Example", args: "[[1,2]]", expected: "2"),
            Test("Secret", hidden: true, args: "[[7]]", expected: "0"));

        GetProblemForEdit.Response response = (await HandleAsync(db, problem.Id)).Value;

        response.ReferenceSolution.ShouldContain("SECRET-REFERENCE");
        response.Status.ShouldBe(ProblemStatus.Published);
        response.Limits.ShouldBe(ProblemLimits.Default);
        response.ETag.ShouldStartWith("\"");
        response.Tests.Select(t => (t.Name, t.IsHidden, t.ArgsJson, t.ExpectedJson)).ShouldBe(
            [("Example", false, "[[1,2]]", "2"), ("Secret", true, "[[7]]", "0")]);
    }

    [Fact]
    public async Task Handle_Should_LinkOriginalAndDraftCopy_When_PublishedProblemIsBeingEdited()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);
        Problem copy = live.CreateDraftCopy(Content("live"), Now).Value;
        db.Problems.Add(copy);
        await db.SaveChangesAsync();

        GetProblemForEdit.Response original = (await HandleAsync(db, live.Id)).Value;
        GetProblemForEdit.Response draft = (await HandleAsync(db, copy.Id)).Value;

        (original.DraftId, original.DraftOfProblemId).ShouldBe((copy.Id, (Guid?)null));
        (draft.DraftId, draft.DraftOfProblemId).ShouldBe(((Guid?)null, live.Id));
        draft.Status.ShouldBe(ProblemStatus.Draft);
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_IdIsUnknown()
    {
        using ApplicationDbContext db = CreateDbContext();

        Result<GetProblemForEdit.Response> result = await HandleAsync(db, Guid.NewGuid());

        result.Error.Type.ShouldBe(ErrorType.NotFound);
    }
}
