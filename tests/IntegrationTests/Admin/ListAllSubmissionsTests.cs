using System.Net;
using System.Net.Http.Json;
using Web.Api.Common;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ListAllSubmissionsTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ListAllSubmissions_Should_ListEveryLearnersSubmitsWithEmailAndSlug_When_Filtered()
    {
        User learner = await CreateUserAsync();
        string slug = UniqueSlug();
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug), Test("Example")));
        await WithDbAsync(db => AddGradedSubmitAsync(db, learner.Id, problem.Id, Verdict.Accepted));
        await WithDbAsync(db => AddGradedSubmitAsync(db, learner.Id, problem.Id, Verdict.WrongAnswer));
        await SignInAsync(Role.Admin);

        PagedList<ListAllSubmissions.Response>? all = await HttpClient.GetFromJsonAsync<PagedList<ListAllSubmissions.Response>>(
            $"admin/submissions?userId={learner.Id}", TestJson.Options);
        PagedList<ListAllSubmissions.Response>? wrong = await HttpClient.GetFromJsonAsync<PagedList<ListAllSubmissions.Response>>(
            $"admin/submissions?userId={learner.Id}&verdict=wrongAnswer", TestJson.Options);

        all.ShouldNotBeNull().Items.Count.ShouldBe(2);
        all.Items.ShouldAllBe(s => s.UserEmail == learner.Email && s.ProblemSlug == slug && s.Kind == SubmissionKind.Submit);
        wrong.ShouldNotBeNull().Items.ShouldHaveSingleItem().Verdict.ShouldBe(Verdict.WrongAnswer);
    }

    [Fact]
    public async Task ListAllSubmissions_Should_Return400_When_VerdictIsUnknown()
    {
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.GetAsync("admin/submissions?verdict=excellent");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Submissions.InvalidFilter");
    }

    [Fact]
    public async Task ListAllSubmissions_Should_Return403_When_AuthorLacksReadAll()
    {
        await SignInAsync(Role.Author);

        (await HttpClient.GetAsync("admin/submissions")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
