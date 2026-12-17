using Microsoft.EntityFrameworkCore;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Features.Users;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/users?q=&amp;role=&amp;page=&amp;pageSize=</c> — the Users table (3A.6, guide 09): email, role, plan, joined,
/// solved count, last active, disabled; demo users labelled. Newest first; <c>q</c> searches the email.
/// </summary>
public static class ListUsers
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    private const int MaxSearchLength = 100;

    public sealed record Query(string? Q = null, Role? Role = null, int Page = 1, int PageSize = DefaultPageSize) : IQuery<PagedList<Response>>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required string Email { get; init; }

        public required Role Role { get; init; }

        public required Plan Plan { get; init; }

        public required bool IsDisabled { get; init; }

        public required bool IsDemo { get; init; }

        public required DateTime CreatedAt { get; init; }

        public required DateTime? DeletedAt { get; init; }

        public required int SolvedCount { get; init; }

        /// <summary>The user's latest Run or Submit; null if they never ran code.</summary>
        public required DateTime? LastActiveAt { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, PagedList<Response>>
    {
        public async Task<Result<PagedList<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            IQueryable<User> users = db.Users.AsNoTracking();

            if (query.Role is { } role)
            {
                users = users.Where(u => u.Role == role);
            }

            // Emails are compared lower-case; translated to SQL (lower(email), strpos).
#pragma warning disable CA1308, CA1304, CA1311, CA1862
            string? search = query.Q?.Trim().ToLowerInvariant().Truncate(MaxSearchLength);
            if (!string.IsNullOrEmpty(search))
            {
                users = users.Where(u => u.Email.ToLower().Contains(search));
            }
#pragma warning restore CA1308, CA1304, CA1311, CA1862

            IQueryable<Response> rows = users
                .OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id)
                .Select(u => new Response
                {
                    Id = u.Id,
                    Email = u.Email,
                    Role = u.Role,
                    Plan = u.Plan,
                    IsDisabled = u.IsDisabled,
                    IsDemo = u.IsDemo,
                    CreatedAt = u.CreatedAt,
                    DeletedAt = u.DeletedAt,
                    SolvedCount = db.UserProblemProgress.Count(p => p.UserId == u.Id && p.SolvedAt != null),
                    LastActiveAt = db.Submissions.Where(s => s.UserId == u.Id).Max(s => (DateTime?)s.CreatedAt)
                });

            return await PagedList<Response>.CreateAsync(
                rows, Math.Max(1, query.Page), Math.Clamp(query.PageSize, 1, MaxPageSize), cancellationToken);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("users", async (
                string? q,
                string? role,
                int? page,
                int? pageSize,
                IQueryHandler<Query, PagedList<Response>> handler,
                CancellationToken cancellationToken) =>
            {
                if (!EnumQuery.TryParse(role, out Role? roleFilter))
                {
                    return CustomResults.Problem(UserErrors.InvalidFilter);
                }

                var query = new Query(q, roleFilter, page ?? 1, pageSize ?? DefaultPageSize);
                return (await handler.Handle(query, cancellationToken)).Match(Results.Ok, CustomResults.Problem);
            })
            .HasPermission(Permissions.UsersManage)
            .WithName(nameof(ListUsers))
            .Produces<PagedList<Response>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        }
    }
}
