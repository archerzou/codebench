using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class CreateProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task CreateProblem_Should_Return201WithAnInvisibleDraft_When_Author()
    {
        string slug = UniqueSlug();
        await SignInAsync(Role.Author);

        using HttpResponseMessage response = await HttpClient.PostAsJsonAsync("admin/problems", Content(slug), TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        CreateProblem.Response? created = await response.Content.ReadFromJsonAsync<CreateProblem.Response>(TestJson.Options);
        created.ShouldNotBeNull();
        response.Headers.Location!.OriginalString.ShouldBe($"/admin/problems/{created.Id}");
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe(created.ETag);

        Problem stored = await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == created.Id));
        (stored.Status, stored.Version).ShouldBe((ProblemStatus.Draft, 0));
        (await HttpClient.GetAsync($"problems/{slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);   // learners can't see drafts
    }

    [Fact]
    public async Task CreateProblem_Should_Return409_When_SlugIsTaken()
    {
        string slug = UniqueSlug();
        await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug)));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("admin/problems", Content(slug), TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.SlugTaken");
    }

    [Fact]
    public async Task CreateProblem_Should_Return400_When_ContentIsInvalid()
    {
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync(
            "admin/problems", Content("Not A Slug") with { Limits = new ProblemLimits(0, 256) }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        string body = await response.Content.ReadAsStringAsync();   // errors carry the validator's code + message
        body.ShouldContain("slug must be lowercase kebab-case");
        body.ShouldContain("must be between 1 and 120");
    }

    [Fact]
    public async Task CreateProblem_Should_Return403_When_Learner()
    {
        await SignInAsync(Role.Learner);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("admin/problems", Content(UniqueSlug()), TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
