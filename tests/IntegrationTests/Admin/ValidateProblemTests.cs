using System.Net;
using System.Text.Json;
using CodeBench.Contracts;
using IntegrationTests.Submissions;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using Web.Api.Messaging;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

/// <summary>
/// 3A.4.1: Validate writes the draft's bundle (hidden tests included) under its content-addressed key and queues the
/// reference solution for the real worker through the outbox — the same path a learner's Submit takes (MQ-01).
/// </summary>
public sealed class ValidateProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ValidateProblem_Should_QueueTheReferenceAgainstTheDraftsBundle_When_Draft()
    {
        string slug = UniqueSlug();
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(slug), Test("Example"), Test("Secret", hidden: true)));
        await SignInAsync(Role.Author);

        Guid validationId = await ValidateAsync(HttpClient, draft.Id);

        ProblemValidation validation = await WithDbAsync(db => db.ProblemValidations.AsNoTracking().SingleAsync(v => v.Id == validationId));
        (validation.ProblemId, validation.Status).ShouldBe((draft.Id, ProblemValidationStatus.Pending));

        OutboxMessage row = await WithDbAsync(db => SubmissionsApi.OutboxRowAsync(db, validationId));
        row.Type.ShouldBe(Subjects.SubmissionsCreated);
        GradeRequested job = JsonSerializer.Deserialize<GradeRequested>(row.Payload, JsonSerializerOptions.Web).ShouldNotBeNull();
        (job.ProblemSlug, job.ProblemVersion, job.IncludeHidden, job.Code).ShouldBe((slug, 0, true, SecretReference));
        job.BundleKey.ShouldBe(Buckets.ValidationBundleKey(slug, validation.Fingerprint));

        ProblemBundle bundle = (await ReadBundleAsync(Factory.Services, job.BundleKey!)).ShouldNotBeNull();
        bundle.Tests.Select(t => (t.Name, t.IsHidden)).ShouldBe([("Example", false), ("Secret", true)]);
    }

    [Fact]
    public async Task ValidateProblem_Should_Return409_When_PublishedOrWithoutTests()
    {
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        Problem empty = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        HttpResponseMessage published = await HttpClient.PostAsync($"admin/problems/{live.Id}/validate", content: null);
        HttpResponseMessage noTests = await HttpClient.PostAsync($"admin/problems/{empty.Id}/validate", content: null);

        published.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await published.Content.ReadAsStringAsync()).ShouldContain("Problems.NotEditable");   // validate its draft copy
        noTests.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await noTests.Content.ReadAsStringAsync()).ShouldContain("Problems.NoTests");
    }

    [Fact]
    public async Task ValidateProblem_Should_Return403_When_Learner()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Learner);

        (await HttpClient.PostAsync($"admin/problems/{draft.Id}/validate", content: null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
