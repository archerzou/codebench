using System.Net;
using System.Net.Http.Json;
using Web.Api.Common;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ListProblemsTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ListProblems_Should_IncludeDraftsAndFoldDraftCopies_When_Author()
    {
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug), Test("Example"), Test("Secret", hidden: true)));
        string draftSlug = UniqueSlug();
        await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(draftSlug)));
        await SignInAsync(Role.Author);
        Guid copyId = await EditPublishedAsync(live.Id, slug);

        // Search by each unique slug: the shared database holds every other test's problems too.
        ListProblems.Response row = (await ListAsync(slug)).ShouldHaveSingleItem();   // the copy is no row of its own
        (row.Id, row.Status, row.TestCount, row.HiddenTestCount, row.DraftId).ShouldBe((live.Id, ProblemStatus.Published, 2, 1, (Guid?)copyId));
        (await ListAsync(draftSlug)).ShouldHaveSingleItem().Status.ShouldBe(ProblemStatus.Draft);
    }

    private async Task<IReadOnlyList<ListProblems.Response>> ListAsync(string search)
    {
        PagedList<ListProblems.Response>? page = await HttpClient.GetFromJsonAsync<PagedList<ListProblems.Response>>(
            $"admin/problems?q={search}", TestJson.Options);
        return page.ShouldNotBeNull().Items;
    }

    [Fact]
    public async Task ListProblems_Should_FilterByStatus_When_Given()
    {
        string slug = UniqueSlug();
        await WithDbAsync(db => AddAsync(db, ProblemStatus.Archived, Content(slug)));
        await SignInAsync(Role.Author);

        PagedList<ListProblems.Response>? page = await HttpClient.GetFromJsonAsync<PagedList<ListProblems.Response>>(
            $"admin/problems?status=Archived&q={slug}", TestJson.Options);

        page.ShouldNotBeNull().Items.ShouldHaveSingleItem().Status.ShouldBe(ProblemStatus.Archived);
    }

    [Theory]
    [InlineData("admin/problems?status=deleted")]
    [InlineData("admin/problems?status=draft,published")]   // a list would OR into one enum value
    [InlineData("admin/problems?track=1")]
    public async Task ListProblems_Should_Return400_When_FilterIsUnknown(string path)
    {
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.InvalidFilter");
    }

    [Fact]
    public async Task ListProblems_Should_Return403_When_Learner()
    {
        await SignInAsync(Role.Learner);

        (await HttpClient.GetAsync("admin/problems")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<Guid> EditPublishedAsync(Guid id, string slug)
    {
        using HttpResponseMessage response = await PutAsync(HttpClient, id, Content(slug, "Edited"), await ETagAsync(HttpClient, id));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<UpdateProblem.Response>(TestJson.Options))!.Id;
    }
}
