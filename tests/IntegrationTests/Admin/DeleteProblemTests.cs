using System.Net;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class DeleteProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task DeleteProblem_Should_RemoveTheDraftAndItsTests_When_Admin()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example"), Test("Secret", hidden: true)));
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"admin/problems/{draft.Id}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await WithDbAsync(db => db.Problems.AnyAsync(p => p.Id == draft.Id))).ShouldBeFalse();
        (await WithDbAsync(db => db.TestCases.AnyAsync(t => t.ProblemId == draft.Id))).ShouldBeFalse();   // FK cascade
    }

    [Fact]
    public async Task DeleteProblem_Should_Return409_When_Published()
    {
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug())));
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"admin/problems/{live.Id}");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.CannotDelete");
    }

    [Fact]
    public async Task DeleteProblem_Should_Return403_When_AuthorLacksProblemsDelete()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        (await HttpClient.DeleteAsync($"admin/problems/{draft.Id}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await WithDbAsync(db => db.Problems.AnyAsync(p => p.Id == draft.Id))).ShouldBeTrue();
    }
}
