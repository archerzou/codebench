using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class UpdateTestCaseTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task UpdateTestCase_Should_ReplaceTheContent_When_Draft()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        Guid testId = await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == draft.Id).Select(t => t.Id).SingleAsync());
        await SignInAsync(Role.Author);

        using HttpResponseMessage response = await HttpClient.PutAsJsonAsync(
            $"admin/problems/{draft.Id}/tests/{testId}", Test("Renamed", hidden: true) with { TimeBudgetMs = 50 }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        TestCase stored = await WithDbAsync(db => db.TestCases.AsNoTracking().SingleAsync(t => t.Id == testId));
        (stored.Name, stored.IsHidden, stored.TimeBudgetMs).ShouldBe(("Renamed", true, (int?)50));
    }

    [Fact]
    public async Task UpdateTestCase_Should_Return404_When_TestBelongsToAnotherProblem()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        Problem other = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Theirs")));
        Guid foreign = await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == other.Id).Select(t => t.Id).SingleAsync());
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"admin/problems/{draft.Id}/tests/{foreign}", Test("Mine"), TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldContain("TestCases.NotFound");
    }
}
