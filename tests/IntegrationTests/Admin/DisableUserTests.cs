using System.Net;
using System.Net.Http.Json;
using IntegrationTests.Authentication;
using Web.Api.Features.Users;

namespace IntegrationTests.Admin;

public sealed class DisableUserTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task DisableUser_Should_RevokeAndRestorePermissionsAtOnce_When_Toggled()
    {
        User target = await CreateUserAsync();
        Authenticate(TestJwt.Create(target.ExternalId));
        (await PermissionsAsync()).ShouldNotBeEmpty();   // cached
        await SignInAsync(Role.Admin);

        (await HttpClient.PutAsJsonAsync($"admin/users/{target.Id}/disabled", new { disabled = true }, TestJson.Options))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Authenticate(TestJwt.Create(target.ExternalId));
        (await PermissionsAsync()).ShouldBeEmpty();      // fails closed on the very next request

        await SignInAsync(Role.Admin);
        (await HttpClient.PutAsJsonAsync($"admin/users/{target.Id}/disabled", new { disabled = false }, TestJson.Options))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Authenticate(TestJwt.Create(target.ExternalId));
        (await PermissionsAsync()).ShouldNotBeEmpty();
    }

    [Fact]
    public async Task DisableUser_Should_Return409_When_DisablingYourself()
    {
        User admin = await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"admin/users/{admin.Id}/disabled", new { disabled = true }, TestJson.Options);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    private async Task<IReadOnlyList<string>> PermissionsAsync() =>
        (await HttpClient.GetFromJsonAsync<GetMe.Response>("me", TestJson.Options)).ShouldNotBeNull().Permissions;
}
