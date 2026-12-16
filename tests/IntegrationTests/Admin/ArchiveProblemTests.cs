using System.Net;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ArchiveProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ArchiveProblem_Should_HideItFromLearnersDespiteTheCache_When_Admin()
    {
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug)));
        (await HttpClient.GetAsync($"problems/{slug}")).StatusCode.ShouldBe(HttpStatusCode.OK);   // now cached (problems:{slug})
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await HttpClient.GetAsync($"problems/{slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);   // QY-05: invalidated
        (await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == live.Id))).Status.ShouldBe(ProblemStatus.Archived);
    }

    [Fact]
    public async Task ArchiveProblem_Should_DeleteItsDraftCopy_When_OneExists()
    {
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug)));
        await SignInAsync(Role.Admin);
        (await PutAsync(HttpClient, live.Id, Content(slug, "Edited"), await ETagAsync(HttpClient, live.Id))).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await WithDbAsync(db => db.Problems.CountAsync(p => p.Slug == slug))).ShouldBe(1);
    }

    [Fact]
    public async Task ArchiveProblem_Should_Return409_When_Draft()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{draft.Id}/archive", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.CannotArchiveDraft");
    }

    [Fact]
    public async Task ArchiveProblem_Should_Return403_When_AuthorLacksProblemsPublish()
    {
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        (await HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
