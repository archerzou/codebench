using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ImportProblemYamlTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private async Task<HttpResponseMessage> ImportAsync(string yaml)
    {
        using var body = new StringContent(yaml, Encoding.UTF8, "application/yaml");
        return await HttpClient.PostAsync("admin/problems/import", body);
    }

    /// <summary>A seeded problem's export under a fresh slug: the round trip export → import.</summary>
    private async Task<(string Yaml, string Slug, Guid SourceId)> ExportedCopyAsync()
    {
        await SeedProblemsAsync();
        Guid source = await ProblemIdAsync("sum-of-evens");
        string slug = UniqueSlug();
        string yaml = await HttpClient.GetStringAsync($"admin/problems/{source}/export");
        return (yaml.Replace("slug: \"sum-of-evens\"", $"slug: \"{slug}\"", StringComparison.Ordinal), slug, source);
    }

    [Fact]
    public async Task ImportProblemYaml_Should_CreateADraftWithEveryTest_When_AnExportIsReimported()
    {
        await SignInAsync(Role.Author);
        (string yaml, string slug, Guid source) = await ExportedCopyAsync();

        using HttpResponseMessage response = await ImportAsync(yaml);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        ImportProblemYaml.Response imported = (await response.Content.ReadFromJsonAsync<ImportProblemYaml.Response>(TestJson.Options)).ShouldNotBeNull();
        response.Headers.Location!.OriginalString.ShouldBe($"/admin/problems/{imported.Id}");
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe(imported.ETag);
        imported.Slug.ShouldBe(slug);

        Problem copy = await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == imported.Id));
        Problem original = await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == source));
        (copy.Status, copy.Version).ShouldBe((ProblemStatus.Draft, 0));   // goes live only through Validate → Publish
        (copy.Title, copy.StatementMarkdown, copy.StarterCode, copy.ReferenceSolution, copy.Limits)
            .ShouldBe((original.Title, original.StatementMarkdown, original.StarterCode, original.ReferenceSolution, original.Limits));

        var tests = await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == imported.Id || t.ProblemId == source)
            .OrderBy(t => t.Order).Select(t => new { t.ProblemId, t.Name, t.IsHidden, t.ArgsJson, t.ExpectedJson, t.TimeBudgetMs }).ToListAsync());
        tests.Where(t => t.ProblemId == imported.Id).Select(t => (t.Name, t.IsHidden, t.ArgsJson, t.ExpectedJson, t.TimeBudgetMs))
            .ShouldBe(tests.Where(t => t.ProblemId == source).Select(t => (t.Name, t.IsHidden, t.ArgsJson, t.ExpectedJson, t.TimeBudgetMs)));
        imported.TestCount.ShouldBe(tests.Count(t => t.ProblemId == source));
        (await HttpClient.GetAsync($"problems/{slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);   // a draft: invisible
    }

    [Fact]
    public async Task ImportProblemYaml_Should_Return409_When_SlugIsTaken()
    {
        await SignInAsync(Role.Author);
        (string yaml, _, _) = await ExportedCopyAsync();
        (await ImportAsync(yaml)).StatusCode.ShouldBe(HttpStatusCode.Created);

        HttpResponseMessage again = await ImportAsync(yaml);

        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await again.Content.ReadAsStringAsync()).ShouldContain("Problems.SlugTaken");
    }

    [Theory]
    [InlineData("slug: [unclosed", "invalid YAML at line")]
    [InlineData("slug: x\nsurprise: 1", "surprise")]   // unknown keys are rejected, as for seed files
    public async Task ImportProblemYaml_Should_Return400InvalidYaml_When_TheFileIsUnreadable(string yaml, string mentions)
    {
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await ImportAsync(yaml);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        string body = await response.Content.ReadAsStringAsync();
        body.ShouldContain("Problems.InvalidYaml");
        body.ShouldContain(mentions);
    }

    [Fact]
    public async Task ImportProblemYaml_Should_ApplyTheEditorsRules_When_TheSeedRulesAllowIt()
    {
        // The seed reader accepts a padded test name; CreateTestCase doesn't (results are matched on trimmed names).
        await SignInAsync(Role.Author);
        (string yaml, _, _) = await ExportedCopyAsync();

        HttpResponseMessage response = await ImportAsync(yaml.Replace("name: \"Example\"", "name: \" Example\"", StringComparison.Ordinal));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("must not start or end with whitespace");
    }

    [Fact]
    public async Task ImportProblemYaml_Should_Return403_When_Learner()
    {
        await SignInAsync(Role.Learner);

        (await ImportAsync("slug: anything")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
