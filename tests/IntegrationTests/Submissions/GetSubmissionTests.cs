using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Submissions;

namespace IntegrationTests.Submissions;

/// <summary>2.2.5: <c>GET /submissions/{id}</c> — owner only (EP-07) and hidden results redacted in the raw JSON (QY-04).</summary>
public sealed class GetSubmissionTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private const string HiddenSecret = "expected 1234567 for the 200k input";

    [Fact]
    public async Task GetSubmission_Should_RedactHiddenResultsInTheJson_When_OwnerReadsIt()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        await SignInAsNewUserAsync();
        Guid id = await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code }));
        await WithDbAsync(async db =>
        {
            Submission submission = await db.Submissions.SingleAsync(s => s.Id == id);
            submission.MarkGraded(Verdict.WrongAnswer, null, DateTime.UtcNow);
            db.SubmissionTestResults.AddRange(
                SubmissionTestResult.Create(id, new SubmissionTestResultContent
                {
                    TestName = "200k elements",
                    IsHidden = true,
                    Passed = false,
                    ElapsedMicros = 400,
                    Message = HiddenSecret,
                    DetailsJson = """{"input":"SECRET-ARGS"}"""
                }),
                SubmissionTestResult.Create(id, new SubmissionTestResultContent { TestName = "Example", Passed = true, ElapsedMicros = 3 }));
            return await db.SaveChangesAsync();
        });

        string json = await HttpClient.GetStringAsync($"submissions/{id}");

        json.ShouldContain("\"verdict\":\"wrongAnswer\"");
        json.ShouldContain("\"200k elements\"");
        json.ShouldContain(GetSubmission.HiddenTestFailedMessage);
        json.ShouldNotContain(HiddenSecret);
        json.ShouldNotContain("SECRET-ARGS");
        json.ShouldNotContain("SumOfEvens");   // the code isn't echoed back either
    }

    [Fact]
    public async Task GetSubmission_Should_Return404_When_SubmissionBelongsToSomeoneElse()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        await SignInAsNewUserAsync();
        Guid id = await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code }));

        await SignInAsNewUserAsync();
        HttpResponseMessage stranger = await HttpClient.GetAsync($"submissions/{id}");
        HttpClient.DefaultRequestHeaders.Authorization = null;
        HttpResponseMessage anonymous = await HttpClient.GetAsync($"submissions/{id}");

        stranger.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        anonymous.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await stranger.Content.ReadAsStringAsync()).ShouldContain("Submissions.NotFound");
    }
}
