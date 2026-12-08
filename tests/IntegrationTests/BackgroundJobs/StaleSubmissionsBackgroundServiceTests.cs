using System.Net;
using System.Net.Http.Json;
using IntegrationTests.Submissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Web.Api.BackgroundJobs;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;

namespace IntegrationTests.BackgroundJobs;

/// <summary>
/// The safety net from the PR #38 review: Pending/Running submissions older than 15 min become Failed, so a lost job
/// or an exhausted result can't leave a submission — and the user's in-flight cap — stuck forever. The shared host has
/// the loop off (<c>StaleSubmissions:Enabled=false</c>); tests call <see cref="StaleSubmissionsBackgroundService.SweepAsync"/>.
/// </summary>
public sealed class StaleSubmissionsBackgroundServiceTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private StaleSubmissionsBackgroundService Sweeper => Factory.Services.GetRequiredService<StaleSubmissionsBackgroundService>();

    private async Task<Submission> InsertAsync(Guid userId, Guid problemId, DateTime createdAt, Action<Submission>? arrange = null)
    {
        var submission = Submission.Create(userId, problemId, 1, SubmissionKind.Submit, SubmissionsApi.Code, createdAt);
        arrange?.Invoke(submission);
        await WithDbAsync(db =>
        {
            db.Submissions.Add(submission);
            return db.SaveChangesAsync();
        });
        return submission;
    }

    private Task<SubmissionStatus> StatusAsync(Guid id) =>
        WithDbAsync(db => db.Submissions.AsNoTracking().Where(s => s.Id == id).Select(s => s.Status).SingleAsync());

    [Fact]
    public async Task SweepAsync_Should_FailOnlyStalePendingOrRunningSubmissions_When_Run()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        User user = await CreateUserAsync();
        DateTime now = DateTime.UtcNow;

        Submission stalePending = await InsertAsync(user.Id, problemId, now.AddMinutes(-20));
        Submission staleRunning = await InsertAsync(user.Id, problemId, now.AddMinutes(-20), s => s.MarkRunning());
        Submission recent = await InsertAsync(user.Id, problemId, now.AddMinutes(-2));
        Submission oldGraded = await InsertAsync(user.Id, problemId, now.AddMinutes(-30), s => s.MarkGraded(Verdict.Accepted, null, now));

        (await Sweeper.SweepAsync(CancellationToken.None)).ShouldBeGreaterThanOrEqualTo(2);

        (await StatusAsync(stalePending.Id)).ShouldBe(SubmissionStatus.Failed);
        (await StatusAsync(staleRunning.Id)).ShouldBe(SubmissionStatus.Failed);
        (await StatusAsync(recent.Id)).ShouldBe(SubmissionStatus.Pending);      // still within the grading window
        (await StatusAsync(oldGraded.Id)).ShouldBe(SubmissionStatus.Graded);    // final states are never touched
    }

    [Fact]
    public async Task SweepAsync_Should_UnblockTheInFlightCap_When_TwoSubmitsAreStuck()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        User user = await SignInAsNewUserAsync();
        await InsertAsync(user.Id, problemId, DateTime.UtcNow.AddMinutes(-20));
        await InsertAsync(user.Id, problemId, DateTime.UtcNow.AddMinutes(-20));

        HttpResponseMessage blocked = await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code });
        blocked.StatusCode.ShouldBe(HttpStatusCode.Conflict);   // two stuck Submits hold both slots

        await Sweeper.SweepAsync(CancellationToken.None);

        await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code }));
    }
}
