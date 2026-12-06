using Web.Api.Authentication;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;
using static Web.Api.UnitTests.Submissions.SubmissionTestData;

namespace Web.Api.UnitTests.Submissions;

/// <summary>2.2.6: the caller's own submissions only (EP-07), newest first, optionally per problem, paged (QY-03).</summary>
public sealed class GetMySubmissionsHandlerTests : BaseHandlerTest
{
    private static Task<Result<PagedList<GetMySubmissions.Response>>> HandleAsync(
        ApplicationDbContext db, IUserContext user, Guid? problemId = null, int page = 1, int pageSize = 20) =>
        new GetMySubmissions.Handler(db, user)
            .Handle(new GetMySubmissions.Query(problemId, page, pageSize), CancellationToken.None);

    private static Submission Add(ApplicationDbContext db, Guid userId, Guid problemId, int minute, SubmissionKind kind = SubmissionKind.Submit)
    {
        var submission = Submission.Create(userId, problemId, 1, kind, "code", Now.AddMinutes(minute));
        db.Submissions.Add(submission);
        return submission;
    }

    [Fact]
    public async Task Handle_Should_ReturnOnlyTheCallersSubmissionsNewestFirst_When_Called()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem first = await AddAsync(db, Content("sum-of-evens", title: "Sum of Evens"));
        Problem second = await AddAsync(db, Content("two-sum"));
        (User user, IUserContext caller) = await SignedInAsync(db);
        (User other, _) = await SignedInAsync(db);
        Submission oldest = Add(db, user.Id, first.Id, 1);
        Submission run = Add(db, user.Id, second.Id, 2, SubmissionKind.Run);
        Submission newest = Add(db, user.Id, first.Id, 3);
        Add(db, other.Id, first.Id, 4);
        await db.SaveChangesAsync();

        PagedList<GetMySubmissions.Response> page = (await HandleAsync(db, caller)).Value;

        page.Items.Select(s => s.Id).ShouldBe([newest.Id, run.Id, oldest.Id]);
        page.TotalCount.ShouldBe(3);
        page.Items[0].ProblemSlug.ShouldBe("sum-of-evens");
        page.Items[0].ProblemTitle.ShouldBe("Sum of Evens");
        page.Items[1].Kind.ShouldBe(SubmissionKind.Run);
    }

    [Fact]
    public async Task Handle_Should_FilterByProblem_When_ProblemIdIsGiven()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem first = await AddAsync(db, Content("sum-of-evens"));
        Problem second = await AddAsync(db, Content("two-sum"));
        (User user, IUserContext caller) = await SignedInAsync(db);
        Add(db, user.Id, first.Id, 1);
        Submission wanted = Add(db, user.Id, second.Id, 2);
        await db.SaveChangesAsync();

        PagedList<GetMySubmissions.Response> page = (await HandleAsync(db, caller, second.Id)).Value;

        page.Items.ShouldHaveSingleItem().Id.ShouldBe(wanted.Id);
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-3, 1_000, 1, GetMySubmissions.MaxPageSize)]
    [InlineData(2, 2, 2, 2)]
    public async Task Handle_Should_ClampPaging_When_ValuesAreOutOfRange(int page, int pageSize, int expectedPage, int expectedSize)
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));
        (User user, IUserContext caller) = await SignedInAsync(db);
        for (int i = 0; i < 5; i++)
        {
            Add(db, user.Id, problem.Id, i);
        }

        await db.SaveChangesAsync();

        PagedList<GetMySubmissions.Response> result = (await HandleAsync(db, caller, page: page, pageSize: pageSize)).Value;

        result.Page.ShouldBe(expectedPage);
        result.PageSize.ShouldBe(expectedSize);
        result.TotalCount.ShouldBe(5);
    }

    [Fact]
    public async Task Handle_Should_ReturnNotProvisioned_When_LocalAccountIsMissing()
    {
        using ApplicationDbContext db = CreateDbContext();

        Result<PagedList<GetMySubmissions.Response>> result = await HandleAsync(db, Unprovisioned());

        result.Error.Code.ShouldBe("Users.NotProvisioned");
    }
}
