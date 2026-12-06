using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CodeBench.Contracts;
using IntegrationTests.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Web.Api;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using Web.Api.Messaging;

namespace IntegrationTests.Submissions;

/// <summary>2.2.1 / 2.2.3 / 2.2.4: <c>POST /runs</c> — anonymous on free problems, 401 on Pro, visible tests only, run + outbox row
/// together (MQ-01), 202 + Location, idempotency and the per-IP limit (EP-06).</summary>
public sealed class CreateRunTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task CreateRun_Should_QueueAVisibleOnlyRun_When_AnonymousCallerRunsAFreeProblem()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");

        Guid id = await SubmissionsApi.AcceptedIdAsync(await HttpClient.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code }));

        (Submission run, OutboxMessage message) = await WithDbAsync(async db =>
        {
            Submission s = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == id);
            OutboxMessage m = await SubmissionsApi.OutboxRowAsync(db, id);
            return (s, m);
        });
        run.UserId.ShouldBeNull();
        run.Kind.ShouldBe(SubmissionKind.Run);
        message.Type.ShouldBe(Subjects.RunsCreated);
        message.ProcessedAt.ShouldBeNull();
        GradeRequested request = JsonSerializer.Deserialize<GradeRequested>(message.Payload, JsonSerializerOptions.Web)!;
        request.ShouldBe(new GradeRequested(id, "sum-of-evens", 1, "algorithms", IncludeHidden: false, SubmissionsApi.Code, 10, 256));

        // The anonymous run is read back by its id alone.
        GetSubmission.Response? result = await HttpClient.GetFromJsonAsync<GetSubmission.Response>($"submissions/{id}", TestJson.Options);
        result!.Status.ShouldBe(SubmissionStatus.Pending);
        result.Tests.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreateRun_Should_Return401_When_AnonymousCallerRunsAProProblem()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("top-k-words");

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Submissions.SignInRequired");
        // A handler-made 401 carries the same challenge as the JwtBearer middleware's (RFC 7235 §3.1).
        response.Headers.WwwAuthenticate.ShouldHaveSingleItem().Scheme.ShouldBe("Bearer");
    }

    [Fact]
    public async Task CreateRun_Should_Return409_When_IdempotencyKeyIsReused()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        string key = Guid.NewGuid().ToString();

        using var first = new HttpRequestMessage(HttpMethod.Post, "runs") { Content = JsonContent.Create(new { problemId, code = SubmissionsApi.Code }) };
        first.Headers.Add("Idempotency-Key", key);
        using var second = new HttpRequestMessage(HttpMethod.Post, "runs") { Content = JsonContent.Create(new { problemId, code = SubmissionsApi.Code }) };
        second.Headers.Add("Idempotency-Key", key);

        await SubmissionsApi.AcceptedIdAsync(await HttpClient.SendAsync(first));
        (await HttpClient.SendAsync(second)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateRun_Should_Return429_When_AnonymousLimitIsExceeded()
    {
        await SeedProblemsAsync();
        Guid problemId = await ProblemIdAsync("sum-of-evens");
        using WebApplicationFactory<Program> strict = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:AnonymousRuns:PermitLimit", "2"));
        using HttpClient client = strict.CreateClient();

        (await client.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await client.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await client.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code })).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        // A signed-in caller has their own bucket, so a busy shared address doesn't stop them.
        User user = await CreateUserAsync();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestJwt.Create(user.ExternalId));
        (await client.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task CreateRun_Should_Return403AndQueueNothing_When_SignedInUserIsDisabled()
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

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("runs", new { problemId, code = SubmissionsApi.Code });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Submissions.NotAllowed");
        (await WithDbAsync(db => db.Submissions.AnyAsync(s => s.UserId == user.Id))).ShouldBeFalse();
    }
}
