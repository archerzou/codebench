using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ReorderTestCasesTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ReorderTestCases_Should_Return204AndRenumber_When_ListIsComplete()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("A"), Test("B"), Test("C")));
        Dictionary<string, Guid> ids = await IdsAsync(draft.Id);
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync(
            $"admin/problems/{draft.Id}/tests/order", new { testIds = new[] { ids["C"], ids["A"], ids["B"] } }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == draft.Id).OrderBy(t => t.Order).Select(t => t.Name).ToListAsync()))
            .ShouldBe(["C", "A", "B"]);
    }

    [Fact]
    public async Task ReorderTestCases_Should_Return400_When_ListIsStale()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("A"), Test("B")));
        Dictionary<string, Guid> ids = await IdsAsync(draft.Id);
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync(
            $"admin/problems/{draft.Id}/tests/order", new { testIds = new[] { ids["B"] } }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("TestCases.OrderMismatch");
    }

    private Task<Dictionary<string, Guid>> IdsAsync(Guid problemId) =>
        WithDbAsync(db => db.TestCases.Where(t => t.ProblemId == problemId).ToDictionaryAsync(t => t.Name, t => t.Id));
}
