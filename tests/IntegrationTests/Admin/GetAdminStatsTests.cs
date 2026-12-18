using System.Net;
using System.Net.Http.Json;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class GetAdminStatsTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task GetAdminStats_Should_ReturnTheDashboardFromSql_When_Admin()
    {
        User learner = await CreateUserAsync();
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        await WithDbAsync(db => AddGradedSubmitAsync(db, learner.Id, problem.Id, Verdict.Accepted));
        await SignInAsync(Role.Admin);

        // An unusual window, so no other test's cached entry (admin:stats:{days}, 60 s) is reused.
        GetAdminStats.Response? stats = await HttpClient.GetFromJsonAsync<GetAdminStats.Response>("admin/stats?days=9", TestJson.Options);

        stats.ShouldNotBeNull();
        stats.Users.Total.ShouldBeGreaterThan(0);
        stats.Problems.Published.ShouldBeGreaterThan(0);
        stats.Submissions.PerDay.Count.ShouldBe(9);                                       // every day, zeros included
        stats.Submissions.PerDay[^1].Date.ShouldBe(DateOnly.FromDateTime(DateTime.UtcNow));
        stats.Submissions.PerDay[^1].Count.ShouldBeGreaterThan(0);
        stats.Submissions.Last24h.ShouldBeGreaterThan(0);
        stats.Submissions.Verdicts.ShouldContainKey("Accepted");
        stats.Submissions.GradingLatencyMs.P50.ShouldNotBeNull();                         // percentile_cont over graded rows
    }

    [Fact]
    public async Task GetAdminStats_Should_Return403_When_AuthorLacksStatsRead()
    {
        await SignInAsync(Role.Author);

        (await HttpClient.GetAsync("admin/stats")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
