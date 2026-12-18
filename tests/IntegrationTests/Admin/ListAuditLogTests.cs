using System.Net;
using System.Net.Http.Json;
using Web.Api.Common;
using Web.Api.Features.Admin;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

/// <summary>3A.6.3 / 3A.6.4: edits made through the admin API are audited with the acting user and listed with before/after.</summary>
public sealed class ListAuditLogTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ListAuditLog_Should_ShowWhoCreatedAndRenamedAProblem_When_FilteredByIt()
    {
        User admin = await SignInAsync(Role.Admin);
        string slug = UniqueSlug();
        using HttpResponseMessage created = await HttpClient.PostAsJsonAsync("admin/problems", Content(slug, "Before"), TestJson.Options);
        CreateProblem.Response problem = (await created.Content.ReadFromJsonAsync<CreateProblem.Response>(TestJson.Options)).ShouldNotBeNull();
        (await PutAsync(HttpClient, problem.Id, Content(slug, "After"), problem.ETag)).StatusCode.ShouldBe(HttpStatusCode.OK);

        PagedList<ListAuditLog.Response>? page = await HttpClient.GetFromJsonAsync<PagedList<ListAuditLog.Response>>(
            $"admin/audit?entity=problem&entityId={problem.Id}", TestJson.Options);

        List<ListAuditLog.Response> rows = [.. page.ShouldNotBeNull().Items];
        rows.Select(r => r.Action).ShouldBe([AuditLog.Updated, AuditLog.Created]);   // newest first
        rows.ShouldAllBe(r => r.ActorUserId == admin.Id && r.ActorEmail == admin.Email && r.EntityType == "Problem");
        ListAuditLog.Response rename = rows[0];
        rename.Before.ShouldNotBeNull().GetProperty("Title").GetString().ShouldBe("Before");
        rename.After.ShouldNotBeNull().GetProperty("Title").GetString().ShouldBe("After");
    }

    [Fact]
    public async Task ListAuditLog_Should_Return400_When_EntityIsUnknown()
    {
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.GetAsync("admin/audit?entity=invoice");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("AuditLogs.UnknownEntityType");
    }

    [Fact]
    public async Task ListAuditLog_Should_Return403_When_AuthorLacksStatsRead()
    {
        await SignInAsync(Role.Author);

        (await HttpClient.GetAsync("admin/audit")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
