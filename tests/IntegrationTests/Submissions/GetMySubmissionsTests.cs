using System.Net;
using System.Net.Http.Json;
using Web.Api.Common;
using Web.Api.Features.Submissions;

namespace IntegrationTests.Submissions;

/// <summary>2.2.6: <c>GET /me/submissions</c> — the caller's own submissions, paged.</summary>
public sealed class GetMySubmissionsTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task GetMySubmissions_Should_ReturnOnlyTheCallersSubmissionsPaged_When_SignedIn()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        await SignInAsNewUserAsync();
        await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code }));
        Guid newest = await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code }));

        PagedList<GetMySubmissions.Response>? page = await HttpClient.GetFromJsonAsync<PagedList<GetMySubmissions.Response>>(
            $"me/submissions?problemId={problemId}&pageSize=1", TestJson.Options);

        page!.TotalCount.ShouldBe(2);
        page.PageSize.ShouldBe(1);
        page.HasNextPage.ShouldBeTrue();
        page.Items.ShouldHaveSingleItem().Id.ShouldBe(newest);
        page.Items[0].ProblemSlug.ShouldBe("sum-of-evens");

        HttpClient.DefaultRequestHeaders.Authorization = null;
        (await HttpClient.GetAsync("me/submissions")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("page=2147483647&pageSize=20")]
    [InlineData("page=107374183&pageSize=20")]
    public async Task GetMySubmissions_Should_ReturnAnEmptyPage_When_PageIsBeyondIntOffsets(string paging)
    {
        await SignInAsNewUserAsync();

        HttpResponseMessage response = await HttpClient.GetAsync($"me/submissions?{paging}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        PagedList<GetMySubmissions.Response>? page = await response.Content.ReadFromJsonAsync<PagedList<GetMySubmissions.Response>>(TestJson.Options);
        page!.Items.ShouldBeEmpty();
        page.HasNextPage.ShouldBeFalse();
    }
}
