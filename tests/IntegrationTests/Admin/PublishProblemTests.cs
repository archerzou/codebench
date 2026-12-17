using System.Net;
using System.Net.Http.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

/// <summary>
/// 3A.4.2 / 3A.4.3 and guide 09's admin tests: publish without a passing validation of the current draft → 409; publish
/// writes <c>{slug}/v{n}</c> to the object store (real NATS) and puts the version live; a draft copy is published onto
/// its original (same id and slug, version + 1).
/// </summary>
public sealed class PublishProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task PublishProblem_Should_PutAValidatedDraftLiveAsVersionOne_When_Admin()
    {
        string slug = UniqueSlug();
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(slug, "Brand new"), Test("Example"), Test("Secret", hidden: true)));
        await SignInAsync(Role.Admin);
        await CompleteValidationAsync(Factory.Services, await ValidateAsync(HttpClient, draft.Id), Verdicts.Accepted, "Example", "Secret");

        using HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{draft.Id}/publish", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        PublishProblem.Response published = (await response.Content.ReadFromJsonAsync<PublishProblem.Response>(TestJson.Options)).ShouldNotBeNull();
        (published.Id, published.Slug, published.Version).ShouldBe((draft.Id, slug, 1));

        (await ReadBundleAsync(Factory.Services, Buckets.ProblemBundleKey(slug, 1))).ShouldNotBeNull().Tests.Count.ShouldBe(2);
        (await HttpClient.GetStringAsync($"problems/{slug}")).ShouldContain("Brand new");   // live for learners
    }

    [Theory]
    [InlineData(null, "never been validated")]
    [InlineData(Verdicts.WrongAnswer, "last validation failed")]
    public async Task PublishProblem_Should_Return409NotValidated_When_NoPassingValidation(string? verdict, string reason)
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Admin);
        if (verdict is not null)
        {
            await CompleteValidationAsync(Factory.Services, await ValidateAsync(HttpClient, draft.Id), verdict, "Example");
        }

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{draft.Id}/publish", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        string body = await response.Content.ReadAsStringAsync();
        body.ShouldContain("Problems.NotValidated");
        body.ShouldContain(reason);
        (await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == draft.Id))).Status.ShouldBe(ProblemStatus.Draft);
    }

    [Fact]
    public async Task PublishProblem_Should_Return409_When_TheDraftChangedAfterItsValidation()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Admin);
        await CompleteValidationAsync(Factory.Services, await ValidateAsync(HttpClient, draft.Id), Verdicts.Accepted, "Example");
        (await HttpClient.PostAsJsonAsync($"admin/problems/{draft.Id}/tests", Test("Unvalidated", hidden: true), TestJson.Options))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{draft.Id}/publish", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("changed since the last validation");
    }

    [Fact]
    public async Task PublishProblem_Should_ReleaseADraftCopyAsTheNextVersionOfItsOriginal_When_Validated()
    {
        // DM-08 end to end: edit a live problem through its copy, validate, publish → same id/slug, version 2, new tests.
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug, "Version one"), Test("Example"), Test("Old secret", hidden: true)));
        await SignInAsync(Role.Admin);
        using HttpResponseMessage edited = await PutAsync(HttpClient, live.Id, Content(slug, "Version two"), await ETagAsync(HttpClient, live.Id));
        Guid copyId = (await edited.Content.ReadFromJsonAsync<UpdateProblem.Response>(TestJson.Options))!.Id;
        Guid oldSecret = await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == copyId && t.Name == "Old secret").Select(t => t.Id).SingleAsync());
        (await HttpClient.DeleteAsync($"admin/problems/{copyId}/tests/{oldSecret}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await HttpClient.PostAsJsonAsync($"admin/problems/{copyId}/tests", Test("New secret", hidden: true), TestJson.Options)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await CompleteValidationAsync(Factory.Services, await ValidateAsync(HttpClient, copyId), Verdicts.Accepted, "Example", "New secret");

        using HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{copyId}/publish", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadFromJsonAsync<PublishProblem.Response>(TestJson.Options)).ShouldBe(new PublishProblem.Response(live.Id, slug, 2));

        Problem stored = await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == live.Id));
        (stored.Title, stored.Version, stored.Status).ShouldBe(("Version two", 2, ProblemStatus.Published));
        (await WithDbAsync(db => db.Problems.AnyAsync(p => p.Id == copyId))).ShouldBeFalse();   // the copy is gone
        (await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == live.Id).OrderBy(t => t.Order).Select(t => t.Name).ToListAsync()))
            .ShouldBe(["Example", "New secret"]);
        (await ReadBundleAsync(Factory.Services, Buckets.ProblemBundleKey(slug, 2))).ShouldNotBeNull().Tests.Select(t => t.Name)
            .ShouldBe(["Example", "New secret"]);
        (await HttpClient.GetStringAsync($"problems/{slug}")).ShouldContain("Version two");
    }

    [Fact]
    public async Task PublishProblem_Should_Return409_When_NoVisibleTest()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Only secret", hidden: true)));
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{draft.Id}/publish", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.NoVisibleTest");
    }

    [Fact]
    public async Task PublishProblem_Should_Return403_When_AuthorLacksProblemsPublish()
    {
        // guide 09: an author can edit but not publish.
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Author);

        (await HttpClient.PostAsync($"admin/problems/{draft.Id}/publish", content: null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
