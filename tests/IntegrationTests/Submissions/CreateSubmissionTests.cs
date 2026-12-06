using System.Net;
using System.Net.Http.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;

namespace IntegrationTests.Submissions;

/// <summary>2.2.2 / 2.2.3: <c>POST /submissions</c> — signed in with <c>submissions:create</c>, all tests, at most two in flight,
/// submission + outbox row together (MQ-01), validation.</summary>
public sealed class CreateSubmissionTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task CreateSubmission_Should_Return401_When_Anonymous()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateSubmission_Should_QueueAllTestsAndCapInFlight_When_SignedIn()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        User user = await SignInAsNewUserAsync();

        Guid first = await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code }));
        await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code }));
        HttpResponseMessage third = await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code });

        third.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await third.Content.ReadAsStringAsync()).ShouldContain("Submissions.TooManyInFlight");

        (int submissions, string subject) = await WithDbAsync(async db => (
            await db.Submissions.CountAsync(s => s.UserId == user.Id),
            (await SubmissionsApi.OutboxRowAsync(db, first)).Type));
        submissions.ShouldBe(2);
        subject.ShouldBe(Subjects.SubmissionsCreated);
    }

    [Fact]
    public async Task CreateSubmission_Should_Return400_When_CodeIsBlank()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        await SignInAsNewUserAsync();

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = "   " });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Code");
    }

    [Fact]
    public async Task CreateSubmission_Should_Return403_When_UserIsDisabled()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        User user = await SignInAsNewUserAsync();
        await WithDbAsync(async db =>
        {
            User tracked = await db.Users.SingleAsync(u => u.Id == user.Id);
            tracked.Disable();
            return await db.SaveChangesAsync();
        });

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
