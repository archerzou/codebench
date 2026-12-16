using System.Net;
using System.Net.Http.Headers;
using IntegrationTests.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Web.Api;
using Web.Api.Authorization;
using Web.Api.Common.Endpoints;
using Web.Api.Database;
using Web.Api.Features.Users;

namespace IntegrationTests.Common.Endpoints;

/// <summary>
/// 3A.1 / EP-04: the <c>/admin</c> route group. Admin slices arrive in 3A.2+, so a probe <see cref="IAdminEndpoint"/>
/// (one route with no extra permission, one with <c>problems:publish</c>) is mapped through the real
/// <see cref="EndpointExtensions.MapEndpoints"/>: the group's sign-in + <c>admin:access</c> apply, and an
/// endpoint's extra permission stacks on top. The metadata check also runs on the real app, so every future admin
/// slice is covered by it.
/// </summary>
public sealed class AdminRouteGroupTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private const string Open = "admin/__probe";
    private const string NeedsPublish = "admin/__probe/publish";

    [Fact]
    public async Task AdminRoutes_Should_Return401_When_Anonymous()
    {
        using WebApplicationFactory<Program> app = WithProbe();
        using HttpClient client = app.CreateClient();

        (await client.GetAsync(Open)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.GetAsync(NeedsPublish)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(Role.Learner, false, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]   // no admin:access
    [InlineData(Role.Author, false, HttpStatusCode.OK, HttpStatusCode.Forbidden)]           // admin:access, can't publish
    [InlineData(Role.Admin, false, HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData(Role.Admin, true, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]      // disabled: no permissions at all
    public async Task AdminRoutes_Should_ApplyTheGroupThenTheEndpointPermission_When_SignedIn(
        Role role, bool disabled, HttpStatusCode open, HttpStatusCode needsPublish)
    {
        User user = await CreateUserAsync(role: role);
        if (disabled)
        {
            await WithDbAsync(async db =>
            {
                (await db.Users.SingleAsync(u => u.Id == user.Id)).Disable();
                return await db.SaveChangesAsync();
            });
        }

        using WebApplicationFactory<Program> app = WithProbe();
        using HttpClient client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.Create(user.ExternalId));

        (await client.GetAsync(Open)).StatusCode.ShouldBe(open);
        (await client.GetAsync(NeedsPublish)).StatusCode.ShouldBe(needsPublish);
    }

    [Fact]
    public void AdminEndpoints_Should_InheritAdminAccessAndTag_When_MappedThroughTheGroup()
    {
        using WebApplicationFactory<Program> app = WithProbe();

        List<RouteEndpoint> admin = AdminEndpoints(app.Services);

        admin.Count(e => e.RoutePattern.RawText!.Contains("__probe", StringComparison.Ordinal)).ShouldBe(2);
        ShouldAllBeGuarded(admin);   // the probe routes and every real admin slice
    }

    [Fact]
    public void AdminEndpoints_Should_AllRequireAdminAccess_When_TheRealAppIsMapped()
    {
        // Every /admin/* route the API ships (3A.2's problem slices onwards): guarded, tagged, never anonymous.
        List<RouteEndpoint> admin = AdminEndpoints(Factory.Services);

        admin.ShouldNotBeEmpty();
        ShouldAllBeGuarded(admin);
    }

    private WebApplicationFactory<Program> WithProbe() =>
        Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddTransient<IAdminEndpoint, ProbeAdminEndpoint>()));

    private static List<RouteEndpoint> AdminEndpoints(IServiceProvider services) =>
        [.. services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => (e.RoutePattern.RawText ?? string.Empty).TrimStart('/')
                .StartsWith(EndpointExtensions.AdminPrefix + "/", StringComparison.OrdinalIgnoreCase))];

    private static void ShouldAllBeGuarded(IReadOnlyList<RouteEndpoint> endpoints)
    {
        foreach (RouteEndpoint endpoint in endpoints)
        {
            string route = endpoint.RoutePattern.RawText ?? endpoint.DisplayName ?? "?";
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Select(a => a.Policy).ShouldContain(Permissions.AdminAccess, route);
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull(route);
            endpoint.Metadata.GetOrderedMetadata<ITagsMetadata>()
                .SelectMany(t => t.Tags).ShouldContain(Tags.Admin, route);
        }
    }

    private sealed class ProbeAdminEndpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("__probe", () => Results.Ok());
            admin.MapGet("__probe/publish", () => Results.Ok()).HasPermission(Permissions.ProblemsPublish);
        }
    }
}
