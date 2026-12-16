using System.Net;
using System.Net.Http.Json;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace IntegrationTests.Admin;

/// <summary>
/// Shared by the admin problem slice tests (3A.2). Every test makes its own problems with a unique slug, sorted after the
/// seeded ones (sort order 1000), so the shared database's catalog tests are unaffected.
/// </summary>
internal static class AdminProblemsApi
{
    public const string SecretReference = "public class Solution { /* ADMIN-SECRET-REFERENCE */ }";

    public static string UniqueSlug() => $"admin-{Guid.NewGuid():N}";

    public static ProblemContent Content(string slug, string title = "Admin test problem") => new()
    {
        Slug = slug,
        Title = title,
        Track = Track.Algorithms,
        Difficulty = Difficulty.Easy,
        GraderKind = GraderKind.Algorithms,
        IsFree = true,
        SortOrder = 1000,
        Signature = "public int Solve(int x)",
        StatementMarkdown = "Return x.",
        StarterCode = "public class Solution { }",
        ReferenceSolution = SecretReference,
        Tags = ["admin-test"]
    };

    public static TestCaseContent Test(string name, bool hidden = false) =>
        new() { Name = name, IsHidden = hidden, ArgsJson = "[1]", ExpectedJson = "1" };

    /// <summary>A problem in the given status, straight into the database (no bundle: these tests never grade).</summary>
    public static async Task<Problem> AddAsync(ApplicationDbContext db, ProblemStatus status, ProblemContent content, params TestCaseContent[] tests)
    {
        var problem = Problem.CreateDraft(content, DateTime.UtcNow);
        if (status != ProblemStatus.Draft)
        {
            problem.Publish(DateTime.UtcNow);
        }

        if (status == ProblemStatus.Archived)
        {
            problem.Archive();
        }

        db.Problems.Add(problem);
        db.TestCases.AddRange(tests.Select((t, i) => TestCase.Create(problem.Id, i, t)));
        await db.SaveChangesAsync();
        return problem;
    }

    /// <summary>The ETag the editor got when it loaded the problem.</summary>
    public static async Task<string> ETagAsync(HttpClient client, Guid id)
    {
        using HttpResponseMessage response = await client.GetAsync($"admin/problems/{id}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return response.Headers.ETag.ShouldNotBeNull().Tag;
    }

    public static async Task<HttpResponseMessage> PutAsync(HttpClient client, Guid id, ProblemContent content, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"admin/problems/{id}")
        {
            Content = JsonContent.Create(content, options: TestJson.Options)
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }
}
