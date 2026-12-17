using System.Net;
using System.Net.Http.Json;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class CreateTestCaseTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task CreateTestCase_Should_Return201AndAppearInTheEditor_When_Draft()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Author);

        using HttpResponseMessage response = await HttpClient.PostAsJsonAsync(
            $"admin/problems/{draft.Id}/tests", Test("Secret", hidden: true), TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        CreateTestCase.Response created = (await response.Content.ReadFromJsonAsync<CreateTestCase.Response>(TestJson.Options)).ShouldNotBeNull();
        response.Headers.Location!.OriginalString.ShouldBe($"/admin/problems/{draft.Id}/tests/{created.Id}");
        created.Order.ShouldBe(1);

        GetProblemForEdit.Response? editor = await HttpClient.GetFromJsonAsync<GetProblemForEdit.Response>($"admin/problems/{draft.Id}", TestJson.Options);
        editor.ShouldNotBeNull().Tests.Select(t => (t.Name, t.IsHidden, t.Order)).ShouldBe([("Example", false, 0), ("Secret", true, 1)]);
    }

    [Fact]
    public async Task CreateTestCase_Should_Return409_When_ProblemIsPublished()
    {
        // DM-08: the live tests never change; edit the draft copy instead.
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync($"admin/problems/{live.Id}/tests", Test("New"), TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.NotEditable");
    }

    [Fact]
    public async Task CreateTestCase_Should_Return409_When_NameIsTaken()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync($"admin/problems/{draft.Id}/tests", Test("Example"), TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("TestCases.NameTaken");
    }

    [Fact]
    public async Task CreateTestCase_Should_Return400_When_ArgsAreNotAList()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync(
            $"admin/problems/{draft.Id}/tests", Test("Bad") with { ArgsJson = "{\"x\":1}" }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("argsJson must be a JSON list");
    }

    [Fact]
    public async Task CreateTestCase_Should_Return403_When_Learner()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Learner);

        (await HttpClient.PostAsJsonAsync($"admin/problems/{draft.Id}/tests", Test("New"), TestJson.Options))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
