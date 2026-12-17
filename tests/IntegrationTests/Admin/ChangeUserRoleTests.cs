using System.Net;
using System.Net.Http.Json;
using IntegrationTests.Authentication;
using Microsoft.EntityFrameworkCore;
using Web.Api.Authorization;
using Web.Api.Features.Admin;
using Web.Api.Features.Users;

namespace IntegrationTests.Admin;

public sealed class ChangeUserRoleTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ChangeUserRole_Should_ApplyOnTheNextRequestAndBeAudited_When_Admin()
    {
        User target = await CreateUserAsync();
        Authenticate(TestJwt.Create(target.ExternalId));
        (await MeAsync()).Permissions.ShouldNotContain(Permissions.AdminAccess);   // now cached: permissions:{sub}
        User admin = await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"admin/users/{target.Id}/role", new { role = "author" }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Authenticate(TestJwt.Create(target.ExternalId));
        (await MeAsync()).Permissions.ShouldContain(Permissions.AdminAccess);      // QY-05: the cache entry was removed

        AuditLog audit = await WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.EntityType == "User" && a.EntityId == target.Id));
        (audit.Action, audit.ActorUserId).ShouldBe((AuditLog.Updated, (Guid?)admin.Id));
        audit.AfterJson.ShouldNotBeNull().ShouldContain("Author");
    }

    [Fact]
    public async Task ChangeUserRole_Should_Return409_When_ChangingOwnRole()
    {
        User admin = await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"admin/users/{admin.Id}/role", new { role = "learner" }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Users.CannotChangeOwnAccount");
    }

    [Fact]
    public async Task ChangeUserRole_Should_Return400AndKeepTheRole_When_RoleIsMissing()
    {
        // PR #63 review: "{}" must not bind to the default (learner) and demote someone.
        User target = await CreateUserAsync(role: Role.Author);
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"admin/users/{target.Id}/role", new { }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == target.Id))).Role.ShouldBe(Role.Author);
    }

    [Fact]
    public async Task ChangeUserRole_Should_Return404_When_UserIsUnknown()
    {
        await SignInAsync(Role.Admin);

        (await HttpClient.PutAsJsonAsync($"admin/users/{Guid.NewGuid()}/role", new { role = "author" }, TestJson.Options))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<GetMe.Response> MeAsync() =>
        (await HttpClient.GetFromJsonAsync<GetMe.Response>("me", TestJson.Options)).ShouldNotBeNull();
}
