using System.Net;
using System.Net.Http.Json;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class GetProblemForEditTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task GetProblemForEdit_Should_ReturnHiddenTestsReferenceAndETag_When_Author()
    {
        // QY-04's only exception: the admin route returns what the public GET /problems/{slug} never does.
        string slug = UniqueSlug();
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug), Test("Example"), Test("Secret", hidden: true)));
        await SignInAsync(Role.Author);

        using HttpResponseMessage response = await HttpClient.GetAsync($"admin/problems/{problem.Id}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        GetProblemForEdit.Response? body = await response.Content.ReadFromJsonAsync<GetProblemForEdit.Response>(TestJson.Options);
        body.ShouldNotBeNull();
        body.ReferenceSolution.ShouldBe(SecretReference);
        body.Tests.Select(t => (t.Name, t.IsHidden, t.ArgsJson)).ShouldBe([("Example", false, "[1]"), ("Secret", true, "[1]")]);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe(body.ETag);   // header and body agree
        response.Headers.ETag.IsWeak.ShouldBeFalse();

        string publicJson = await HttpClient.GetStringAsync($"problems/{slug}");
        publicJson.ShouldNotContain("ADMIN-SECRET-REFERENCE");
    }

    [Fact]
    public async Task GetProblemForEdit_Should_Return404_When_IdIsUnknown()
    {
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.GetAsync($"admin/problems/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.NotFound");
    }

    [Fact]
    public async Task GetProblemForEdit_Should_Return403_When_Learner()
    {
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug())));
        await SignInAsync(Role.Learner);

        (await HttpClient.GetAsync($"admin/problems/{problem.Id}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
