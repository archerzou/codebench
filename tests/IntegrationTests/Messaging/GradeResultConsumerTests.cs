using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using CodeBench.Contracts;
using IntegrationTests.Submissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Web.Api.Features.Progress;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;

namespace IntegrationTests.Messaging;

/// <summary>
/// 2.6 end to end on real Postgres + NATS: a <c>GradeCompleted</c> published on <c>results.graded</c> is picked up by the
/// API's <c>api-results</c> consumer and turns a Pending submission into a graded one (hidden results redacted over
/// HTTP), updates progress, and is acked; redelivery changes nothing; a malformed message doesn't block the queue.
/// </summary>
public sealed class GradeResultConsumerTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private const string HiddenSecret = "expected 424242 for the hidden input";

    private INatsJSContext JetStream => Factory.Services.GetRequiredService<INatsJSContext>();

    private async Task<(User User, Guid SubmissionId)> PendingSubmitAsync()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        User user = await SignInAsNewUserAsync();
        Guid id = await SubmissionsApi.AcceptedIdAsync(
            await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code }));
        return (user, id);
    }

    private static GradeCompleted Result(Guid submissionId, string verdict = Verdicts.WrongAnswer) => new(
        submissionId,
        verdict,
        null,
        [
            new TestOutcome("Example", true, 12, 0, null, null),
            new TestOutcome("200k elements", false, 4_100, 2_048, HiddenSecret, JsonElement.Parse("""{"args":"SECRET-ARGS"}"""))
        ],
        DateTimeOffset.UtcNow);

    private async Task PublishAsync(GradeCompleted result, string msgId)
    {
        PubAckResponse ack = await JetStream.PublishAsync(
            Subjects.Graded,
            JsonSerializer.SerializeToUtf8Bytes(result, JsonSerializerOptions.Web),
            opts: new NatsJSPubOpts { MsgId = msgId });
        ack.EnsureSuccess();
    }

    private async Task<GetSubmission.Response> WhenFinalAsync(Guid id)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            GetSubmission.Response? response = await HttpClient.GetFromJsonAsync<GetSubmission.Response>($"submissions/{id}", TestJson.Options);
            if (response!.Status is SubmissionStatus.Graded or SubmissionStatus.Failed || clock.Elapsed > TimeSpan.FromSeconds(15))
            {
                return response;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
    }

    /// <summary>Everything delivered to <c>api-results</c> has been acked or terminated.</summary>
    private async Task ShouldDrainAsync()
    {
        var clock = Stopwatch.StartNew();
        INatsJSConsumer consumer;
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
            consumer = await JetStream.GetConsumerAsync(Streams.Results, Consumers.ApiResults);
        }
        while ((consumer.Info.NumPending > 0 || consumer.Info.NumAckPending > 0) && clock.Elapsed < TimeSpan.FromSeconds(15));

        consumer.Info.NumPending.ShouldBe(0UL);
        consumer.Info.NumAckPending.ShouldBe(0);
    }

    [Fact]
    public async Task GradeResultConsumer_Should_GradeTheSubmissionAndRecordProgress_When_AResultArrives()
    {
        (User user, Guid id) = await PendingSubmitAsync();

        await PublishAsync(Result(id), $"graded-{id}");
        GetSubmission.Response graded = await WhenFinalAsync(id);

        graded.Status.ShouldBe(SubmissionStatus.Graded);
        graded.Verdict.ShouldBe(Verdict.WrongAnswer);
        graded.Tests.Select(t => t.Name).ShouldBe(["Example", "200k elements"]);   // problem order
        GetSubmission.Response.TestResult hidden = graded.Tests.Single(t => t.Hidden);
        hidden.Name.ShouldBe("200k elements");
        hidden.Message.ShouldBe(GetSubmission.HiddenTestFailedMessage);

        string json = await HttpClient.GetStringAsync($"submissions/{id}");
        json.ShouldNotContain(HiddenSecret);
        json.ShouldNotContain("SECRET-ARGS");

        UserProblemProgress progress = await WithDbAsync(db => db.UserProblemProgress.AsNoTracking().SingleAsync(p => p.UserId == user.Id));
        progress.Attempts.ShouldBe(1);
        progress.BestVerdict.ShouldBe(Verdict.WrongAnswer);
        await ShouldDrainAsync();
    }

    [Fact]
    public async Task GradeResultConsumer_Should_ChangeNothing_When_TheSameResultArrivesTwice()
    {
        (User user, Guid id) = await PendingSubmitAsync();

        await PublishAsync(Result(id), $"graded-{id}");
        await WhenFinalAsync(id);
        await PublishAsync(Result(id, Verdicts.Accepted), $"graded-{id}-again");   // a new Msg-Id gets past dedupe
        await ShouldDrainAsync();

        (await WhenFinalAsync(id)).Verdict.ShouldBe(Verdict.WrongAnswer);   // the first verdict wins
        (await WithDbAsync(db => db.SubmissionTestResults.CountAsync(r => r.SubmissionId == id))).ShouldBe(2);
        (await WithDbAsync(db => db.UserProblemProgress.AsNoTracking().SingleAsync(p => p.UserId == user.Id))).Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task GradeResultConsumer_Should_KeepConsuming_When_AMessageIsMalformed()
    {
        (_, Guid id) = await PendingSubmitAsync();

        PubAckResponse garbage = await JetStream.PublishAsync(Subjects.Graded, "{not json"u8.ToArray());
        garbage.EnsureSuccess();
        await PublishAsync(Result(id, Verdicts.Accepted), $"graded-{id}");

        (await WhenFinalAsync(id)).Verdict.ShouldBe(Verdict.Accepted);
        await ShouldDrainAsync();   // the malformed one was terminated, not left un-acked
    }
}
