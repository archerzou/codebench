using System.Net;
using Microsoft.EntityFrameworkCore;
using Web.Api.Database.Seeding;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ExportProblemYamlTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ExportProblemYaml_Should_DownloadASeedFileThatReadsBackToTheProblem_When_Author()
    {
        await SeedProblemsAsync();
        Guid id = await ProblemIdAsync("sum-of-evens");
        await SignInAsync(Role.Author);

        using HttpResponseMessage response = await HttpClient.GetAsync($"admin/problems/{id}/export");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/yaml");
        response.Content.Headers.ContentDisposition!.FileName.ShouldBe("sum-of-evens.problem.yaml");

        ProblemDefinition read = ProblemDefinitionReader.Read(await response.Content.ReadAsStringAsync(), "export");
        Problem stored = await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == id));
        (read.Slug, read.Title, read.Signature, read.Reference).ShouldBe((stored.Slug, stored.Title, stored.Signature, stored.ReferenceSolution));
        List<string> storedTests = await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == id).OrderBy(t => t.Order).Select(t => t.Name).ToListAsync());
        read.Tests.Select(t => t.Name).ShouldBe(storedTests);
        read.Tests.Count(t => t.Hidden).ShouldBeGreaterThan(0);   // admin export: hidden tests included (QY-04 exception)
    }

    [Fact]
    public async Task ExportProblemYaml_Should_Return404_When_IdIsUnknown()
    {
        await SignInAsync(Role.Author);

        (await HttpClient.GetAsync($"admin/problems/{Guid.NewGuid()}/export")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ExportProblemYaml_Should_Return403_When_Learner()
    {
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Learner);

        (await HttpClient.GetAsync($"admin/problems/{problem.Id}/export")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
