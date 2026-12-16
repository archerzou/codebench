namespace Web.Api.Common.Endpoints;

/// <summary>
/// An admin slice's endpoint (EP-04, build plan 3A.1). <see cref="EndpointExtensions.MapEndpoints"/> maps it inside
/// the one <c>/admin</c> route group, which already requires a signed-in caller with <c>admin:access</c> and tags it
/// <c>Admin</c>; the slice adds only its extra permission (<c>.HasPermission(Permissions.ProblemsPublish)</c>) or
/// nothing. Routes are relative to the group: <c>admin.MapGet("problems", …)</c> serves <c>GET /admin/problems</c>.
/// A separate interface (not <see cref="IEndpoint"/>) so an admin route can't be mapped outside the group by mistake.
/// </summary>
public interface IAdminEndpoint
{
    void MapEndpoint(RouteGroupBuilder admin);
}
