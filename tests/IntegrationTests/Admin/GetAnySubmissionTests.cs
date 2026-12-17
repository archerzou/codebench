using System.Net;
using System.Net.Http.Json;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class GetAnySubmissionTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task GetAnySubmission_Should_ShowTheCodeAndHiddenDetails_When_Admin()
    {
        // QY-04's admin exception: the learner's own view redacts the hidden result; this one doesn't.
        User learner = await CreateUserAsync();
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example"), Test("Secret", hidden: true)));
        Submission submit = await WithDbAsync(db => AddGradedSubmitAsync(db, learner.Id, problem.Id, Verdict.WrongAnswer, code: "class LearnersCode { }"));
        await SignInAsync(Role.Admin);

        GetAnySubmission.Response? response = await HttpClient.GetFromJsonAsync<GetAnySubmission.Response>($"admin/submissions/{submit.Id}", TestJson.Options);

        response.ShouldNotBeNull();
        (response.Code, response.UserEmail, response.Verdict).ShouldBe(("class LearnersCode { }", learner.Email, (Verdict?)Verdict.WrongAnswer));
        GetAnySubmission.TestResult secret = response.Tests.Single(t => t.Name == "Secret");
        (secret.Hidden, secret.Message).ShouldBe((true, "expected 42, got 41"));
        secret.Details.ShouldNotBeNull().GetProperty("expected").GetInt32().ShouldBe(42);
        response.Tests.Select(t => t.Name).ShouldBe(["Example", "Secret"]);   // problem order
    }

    [Fact]
    public async Task GetAnySubmission_Should_Return404_When_IdIsUnknown()
    {
        await SignInAsync(Role.Admin);

        (await HttpClient.GetAsync($"admin/submissions/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
