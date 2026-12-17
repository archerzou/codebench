using System.Net;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class DeleteTestCaseTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task DeleteTestCase_Should_Return204AndRemoveIt_When_Draft()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Keep"), Test("Drop")));
        Guid drop = await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == draft.Id && t.Name == "Drop").Select(t => t.Id).SingleAsync());
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"admin/problems/{draft.Id}/tests/{drop}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == draft.Id).Select(t => t.Name).ToListAsync())).ShouldBe(["Keep"]);
    }

    [Fact]
    public async Task DeleteTestCase_Should_Return409AndKeepIt_When_ProblemIsPublished()
    {
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        Guid id = await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == live.Id).Select(t => t.Id).SingleAsync());
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"admin/problems/{live.Id}/tests/{id}");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await WithDbAsync(db => db.TestCases.AnyAsync(t => t.Id == id))).ShouldBeTrue();
    }
}
