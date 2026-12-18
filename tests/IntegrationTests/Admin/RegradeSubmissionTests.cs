using System.Net;
using System.Net.Http.Json;
using CodeBench.Contracts;
using IntegrationTests.Submissions;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using Web.Api.Messaging;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class RegradeSubmissionTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task RegradeSubmission_Should_QueueANewSubmissionOfTheSameCode_When_Admin()
    {
        User learner = await CreateUserAsync();
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        Submission original = await WithDbAsync(db => AddGradedSubmitAsync(db, learner.Id, problem.Id, Verdict.InternalError, code: "class RegradeMe { }"));
        await SignInAsync(Role.Admin);

        using HttpResponseMessage response = await HttpClient.PostAsync($"admin/submissions/{original.Id}/regrade", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        Guid regradeId = (await response.Content.ReadFromJsonAsync<RegradeSubmission.Response>(TestJson.Options))!.Id;
        response.Headers.Location!.OriginalString.ShouldBe($"/admin/submissions/{regradeId}");

        Submission regrade = await WithDbAsync(db => db.Submissions.AsNoTracking().SingleAsync(s => s.Id == regradeId));
        (regrade.UserId, regrade.Code, regrade.Kind, regrade.Status).ShouldBe(((Guid?)learner.Id, "class RegradeMe { }", SubmissionKind.Submit, SubmissionStatus.Pending));
        (await WithDbAsync(db => SubmissionsApi.OutboxRowAsync(db, regradeId))).Type.ShouldBe(Subjects.SubmissionsCreated);   // MQ-01
        (await WithDbAsync(db => db.Submissions.AsNoTracking().SingleAsync(s => s.Id == original.Id))).Verdict.ShouldBe(Verdict.InternalError);   // history kept
    }

    [Fact]
    public async Task RegradeSubmission_Should_Return409_When_TheLearnerAlreadyHasTwoInFlight()
    {
        // PR #63 review / DM-09: a regraded Submit counts against the learner's in-flight limit like any other.
        User learner = await CreateUserAsync();
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        Submission original = await WithDbAsync(db => AddGradedSubmitAsync(db, learner.Id, problem.Id, Verdict.InternalError));
        await WithDbAsync(async db =>
        {
            db.Submissions.AddRange(
                Submission.Create(learner.Id, problem.Id, 1, SubmissionKind.Submit, "class A { }", DateTime.UtcNow),
                Submission.Create(learner.Id, problem.Id, 1, SubmissionKind.Submit, "class B { }", DateTime.UtcNow));
            return await db.SaveChangesAsync();
        });
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/submissions/{original.Id}/regrade", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Submissions.TooManyInFlight");
    }

    [Fact]
    public async Task RegradeSubmission_Should_Return404_When_IdIsUnknown()
    {
        await SignInAsync(Role.Admin);

        (await HttpClient.PostAsync($"admin/submissions/{Guid.NewGuid()}/regrade", content: null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
