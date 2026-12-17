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
/// <c>PUT /admin/users/{id}/role</c> with <c>{ "role": "author" }</c> (3A.6, <c>users:manage</c>). Roles live in our database
/// (SC-03); the change takes effect on the user's next request because <c>permissions:{externalId}</c> is removed (QY-05).
/// The audit interceptor records it (before/after role, acting admin). An admin can't change their own role (409), so
/// the last admin can't demote themselves; a user deleted in Clerk → 409 <c>Users.Deleted</c>.
/// </summary>
public static class ChangeUserRole
{
    /// <summary><c>role</c> is required: an empty body must not bind to the default (<c>learner</c>) and demote someone.</summary>
    public sealed record Request([property: JsonRequired] Role Role);

    public sealed record Command(Guid UserId, Role Role) : ICommand;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.UserId).NotEmpty();
            RuleFor(c => c.Role).IsInEnum();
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

            if (user.DeletedAt is not null)
            {
                return Result.Failure(UserErrors.Deleted(user.Id));
            }

            user.ChangeRole(command.Role);
            await db.SaveChangesAsync(cancellationToken);
            await PermissionCacheKeys.InvalidateAsync(cache, user.ExternalId, cancellationToken);

            return Result.Success();
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPut("users/{id:guid}/role", async (Guid id, Request request, ICommandHandler<Command> handler, CancellationToken cancellationToken) =>
                (await handler.Handle(new Command(id, request.Role), cancellationToken)).Match(Results.NoContent, CustomResults.Problem))
            .HasPermission(Permissions.UsersManage)
            .WithName(nameof(ChangeUserRole))
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        }
    }
}
