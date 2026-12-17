using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Users;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>PUT /admin/users/{id}/disabled</c> with <c>{ "disabled": true | false }</c> — the Users table's toggle (3A.6,
/// <c>users:manage</c>). A disabled user keeps their history but gets no permissions (the permission handler fails closed,
/// SC-03); <c>permissions:{externalId}</c> is removed so it applies on their next request. Re-enabling a user deleted in
/// Clerk → 409 <c>Users.Deleted</c>; an admin can't disable themselves (409).
/// </summary>
public static class DisableUser
{
    /// <summary><c>disabled</c> is required: an empty body must not bind to <c>false</c> and re-enable someone.</summary>
    public sealed record Request([property: JsonRequired] bool Disabled);

    public sealed record Command(Guid UserId, bool Disabled) : ICommand;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.UserId).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext db, IUserContext userContext, HybridCache cache) : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            if (userContext.TryGetUserId(out Guid callerId) && callerId == command.UserId)
            {
                return Result.Failure(UserErrors.CannotChangeOwnAccount);
            }

            User? user = await db.Users.SingleOrDefaultAsync(u => u.Id == command.UserId, cancellationToken);
            if (user is null)
            {
                return Result.Failure(UserErrors.NotFound(command.UserId));
            }

            if (command.Disabled)
            {
                user.Disable();
            }
            else
            {
                Result enabled = user.Enable();
                if (enabled.IsFailure)
                {
                    return enabled;
                }
            }

            await db.SaveChangesAsync(cancellationToken);
            await PermissionCacheKeys.InvalidateAsync(cache, user.ExternalId, cancellationToken);

            return Result.Success();
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPut("users/{id:guid}/disabled", async (Guid id, Request request, ICommandHandler<Command> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id, request.Disabled), cancellationToken)).Match(Results.NoContent, CustomResults.Problem))
            .HasPermission(Permissions.UsersManage)
            .WithName(nameof(DisableUser))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
