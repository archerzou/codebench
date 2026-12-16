using System.Reflection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Web.Api.Authorization;
using Web.Api.Common;

namespace Web.Api.Common.Endpoints;

public static class EndpointExtensions
{
    /// <summary>Route prefix of the admin group (guide 09 "Admin API").</summary>
    public const string AdminPrefix = "admin";

    public static IServiceCollection AddEndpoints(this IServiceCollection services, Assembly assembly)
    {
        services.TryAddEnumerable(Describe(assembly, typeof(IEndpoint)));
        services.TryAddEnumerable(Describe(assembly, typeof(IAdminEndpoint)));

        return services;
    }

    public static IApplicationBuilder MapEndpoints(
        this WebApplication app,
        RouteGroupBuilder? routeGroupBuilder = null)
    {
        IEndpointRouteBuilder builder = routeGroupBuilder is null ? app : routeGroupBuilder;

        foreach (IEndpoint endpoint in app.Services.GetRequiredService<IEnumerable<IEndpoint>>())
        {
            endpoint.MapEndpoint(builder);
        }

        // EP-04: every admin slice inherits sign-in + admin:access and the Admin tag from this one group.
        RouteGroupBuilder admin = builder.MapGroup(AdminPrefix)
            .RequireAuthorization()
            .HasPermission(Permissions.AdminAccess)
            .WithTags(Tags.Admin);

        foreach (IAdminEndpoint endpoint in app.Services.GetRequiredService<IEnumerable<IAdminEndpoint>>())
        {
            endpoint.MapEndpoint(admin);
        }

        return app;
    }

    /// <summary>Requires a permission from our database (SC-03); works on an endpoint or a route group.</summary>
    public static TBuilder HasPermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        return builder.RequireAuthorization(permission);
    }

    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder)
    {
        return builder.AddEndpointFilter<IdempotencyFilter>();
    }

    private static ServiceDescriptor[] Describe(Assembly assembly, Type endpointInterface) =>
        [.. assembly
            .DefinedTypes
            .Where(type => type is { IsAbstract: false, IsInterface: false } && type.IsAssignableTo(endpointInterface))
            .Select(type => ServiceDescriptor.Transient(endpointInterface, type))];
}
