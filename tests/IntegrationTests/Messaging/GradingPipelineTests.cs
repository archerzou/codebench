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
using Web.Api.Messaging;

namespace IntegrationTests.Messaging;

/// <summary>
/// 2.12 — the API's half of the grading pipeline in one pass, on real Postgres + NATS (JetStream), with a fake worker:
/// <c>POST /submissions</c> (or <c>/runs</c>) → submission + outbox row in one save → <see cref="OutboxPublisher"/> → the
/// job on <c>jobs.submissions.created</c> (<c>Msg-Id</c> = outbox id) → the fake worker takes it off <c>JOBS</c> and
/// answers on <c>results.graded</c> (<c>Msg-Id graded-{id}</c>, as the real worker does) → <c>api-results</c> grades the
/// submission and records progress → <c>GET /submissions/{id}</c> shows it. The slice tests cover each hop on its own;
/// this proves they connect (subject, payload shape and ids agree end to end).
/// </summary>
public sealed class GradingPipelineTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private INatsJSContext JetStream => Factory.Services.GetRequiredService<INatsJSContext>();

    private OutboxPublisher Publisher => Factory.Services.GetRequiredService<OutboxPublisher>();

    /// <summary>Publishes batches until the submission's outbox row is processed (other tests' rows may be ahead of it).</summary>
    private async Task<OutboxMessage> PublishUntilProcessedAsync(Guid submissionId)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            await Publisher.PublishBatchAsync(CancellationToken.None);
            OutboxMessage row = await WithDbAsync(db => SubmissionsApi.OutboxRowAsync(db, submissionId));
            if (row.ProcessedAt is not null)
            {
                row.Error.ShouldBeNull();
                return row;
            }

            clock.Elapsed.ShouldBeLessThan(Patience, "the outbox row was never published");
        }
    }

    /// <summary>
    /// The fake worker's fetch: reads <paramref name="subject"/> on JOBS until the message with <paramref name="msgId"/>
    /// shows up and acks only that one (other tests' jobs stay in the stream untouched).
    /// </summary>
    private async Task<GradeRequested> TakeJobAsync(string subject, string msgId)
    {
        INatsJSConsumer consumer = await JetStream.CreateOrUpdateConsumerAsync(Streams.Jobs, new ConsumerConfig
        {
            Name = $"fake-worker-{Guid.NewGuid():N}",
            FilterSubject = subject,
            AckPolicy = ConsumerConfigAckPolicy.Explicit
        });
        try
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < Patience)
            {
                await foreach (INatsJSMsg<byte[]> message in consumer.FetchAsync<byte[]>(
                                   new NatsJSFetchOpts { MaxMsgs = 100, Expires = TimeSpan.FromSeconds(2) }))
                {
                    if (message.Headers?["Nats-Msg-Id"].ToString() == msgId)
                    {
                        message.Subject.ShouldBe(subject);
                        await message.AckAsync();   // MQ-03: the worker acks after publishing; here the answer follows
                        return JsonSerializer.Deserialize<GradeRequested>(message.Data, JsonSerializerOptions.Web)!;
                    }
                }
            }

            throw new ShouldAssertException($"No job with Msg-Id {msgId} on {subject}");
        }
        finally
        {
            await JetStream.DeleteConsumerAsync(Streams.Jobs, consumer.Info.Name);
        }
    }

    /// <summary>What the worker publishes for a job: every test passed (hidden ones only when the job includes them).</summary>
    private async Task AnswerAsync(GradeRequested job)
    {
        List<TestOutcome> tests = [new("Example", true, 9, 0, null, null)];
        if (job.IncludeHidden)
        {
            tests.Add(new TestOutcome("200k elements", true, 3_900, 0, null, null));
        }

        var completed = new GradeCompleted(job.SubmissionId, Verdicts.Accepted, null, tests, DateTimeOffset.UtcNow);
        PubAckResponse ack = await JetStream.PublishAsync(
            Subjects.Graded,
            JsonSerializer.SerializeToUtf8Bytes(completed, JsonSerializerOptions.Web),
            opts: new NatsJSPubOpts { MsgId = $"graded-{job.SubmissionId}" });
        ack.EnsureSuccess();
    }

    private async Task<GetSubmission.Response> WhenFinalAsync(Guid id)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            GetSubmission.Response? response = await HttpClient.GetFromJsonAsync<GetSubmission.Response>($"submissions/{id}", TestJson.Options);
            if (response!.Status is SubmissionStatus.Graded or SubmissionStatus.Failed || clock.Elapsed > Patience)
            {
                return response;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
    }

    [Fact]
    public async Task GradingPipeline_Should_CarryASubmitFromPostToGradedProgress_When_AWorkerAnswers()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        User user = await SignInAsNewUserAsync();

        Guid id = await SubmissionsApi.AcceptedIdAsync(
            await HttpClient.PostAsJsonAsync("submissions", new { problemId, code = SubmissionsApi.Code }));

        // Submission and its job were written together (MQ-01) and nothing is on NATS yet.
        OutboxMessage queued = await WithDbAsync(db => SubmissionsApi.OutboxRowAsync(db, id));
        queued.Type.ShouldBe(Subjects.SubmissionsCreated);
        queued.ProcessedAt.ShouldBeNull();

        OutboxMessage published = await PublishUntilProcessedAsync(id);
        GradeRequested job = await TakeJobAsync(Subjects.SubmissionsCreated, published.Id.ToString());
        job.ShouldBe(new GradeRequested(id, "sum-of-evens", 1, "algorithms", IncludeHidden: true, SubmissionsApi.Code, 10, 256));

        await AnswerAsync(job);
        GetSubmission.Response graded = await WhenFinalAsync(id);

        graded.Status.ShouldBe(SubmissionStatus.Graded);
        graded.Verdict.ShouldBe(Verdict.Accepted);
        graded.Tests.Select(t => (t.Name, t.Hidden, t.Passed)).ShouldBe([("Example", false, true), ("200k elements", true, true)]);
        UserProblemProgress progress = await WithDbAsync(db =>
            db.UserProblemProgress.AsNoTracking().SingleAsync(p => p.UserId == user.Id && p.ProblemId == problemId));
        progress.Attempts.ShouldBe(1);
        progress.BestVerdict.ShouldBe(Verdict.Accepted);
        progress.SolvedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task GradingPipeline_Should_CarryAnAnonymousRunOnJobsRunsCreatedWithoutProgress_When_AWorkerAnswers()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");

        int progressBefore = await WithDbAsync(db => db.UserProblemProgress.CountAsync(p => p.ProblemId == problemId));
        Guid id = await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code }));

        OutboxMessage published = await PublishUntilProcessedAsync(id);
        published.Type.ShouldBe(Subjects.RunsCreated);
        GradeRequested job = await TakeJobAsync(Subjects.RunsCreated, published.Id.ToString());
        job.IncludeHidden.ShouldBeFalse();   // a Run never grades hidden tests

        await AnswerAsync(job);
        GetSubmission.Response graded = await WhenFinalAsync(id);

        graded.Status.ShouldBe(SubmissionStatus.Graded);
        graded.Kind.ShouldBe(SubmissionKind.Run);
        graded.Tests.ShouldHaveSingleItem().Name.ShouldBe("Example");
        // Runs never count as attempts (and an anonymous one has nobody to record progress for).
        (await WithDbAsync(db => db.UserProblemProgress.CountAsync(p => p.ProblemId == problemId))).ShouldBe(progressBefore);
    }
}
