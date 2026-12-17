using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>GET /admin/audit?entity=&amp;entityId=&amp;actor=&amp;page=&amp;pageSize=</c> — the audit log, newest first (3A.6,
/// <c>stats:read</c>): who changed which problem, test or role, with the before / after JSON for a diff view.
/// <c>entity</c> is the type (<c>Problem</c>, <c>TestCase</c>, <c>User</c>, any case); <c>actor</c> a user id.
/// </summary>
public static class ListAuditLog
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    public sealed record Query(string? EntityType = null, Guid? EntityId = null, Guid? ActorUserId = null, int Page = 1, int PageSize = DefaultPageSize)
        : IQuery<PagedList<Response>>;

    public sealed record Response
    {
        public required Guid Id { get; init; }

        public required DateTime At { get; init; }

        public required Guid? ActorUserId { get; init; }

        public required string? ActorEmail { get; init; }

        public required string Action { get; init; }

        public required string EntityType { get; init; }

        public required Guid EntityId { get; init; }

        public required JsonElement? Before { get; init; }

        public required JsonElement? After { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext db) : IQueryHandler<Query, PagedList<Response>>
    {
        private static readonly string[] EntityTypes = ["Problem", "TestCase", "User"];

        public async Task<Result<PagedList<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            IQueryable<AuditLog> rows = db.AuditLogs.AsNoTracking();

            if (query.EntityType is { } requested && !string.IsNullOrWhiteSpace(requested))
            {
                string wanted = requested.Trim();
                string? entityType = EntityTypes.FirstOrDefault(t => string.Equals(t, wanted, StringComparison.OrdinalIgnoreCase));
                if (entityType is null)
                {
                    return Result.Failure<PagedList<Response>>(AuditErrors.UnknownEntityType);
                }

                rows = rows.Where(a => a.EntityType == entityType);
            }

            if (query.EntityId is { } entityId)
            {
                rows = rows.Where(a => a.EntityId == entityId);
            }

            if (query.ActorUserId is { } actor)
            {
                rows = rows.Where(a => a.ActorUserId == actor);
            }

            PagedList<Row> page = await PagedList<Row>.CreateAsync(
                rows.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Select(a => new Row(
                    a.Id, a.At, a.ActorUserId,
                    db.Users.Where(u => u.Id == a.ActorUserId).Select(u => u.Email).FirstOrDefault(),
                    a.Action, a.EntityType, a.EntityId, a.BeforeJson, a.AfterJson)),
                Math.Max(1, query.Page),
                Math.Clamp(query.PageSize, 1, MaxPageSize),
                cancellationToken);

            // The JSON is parsed after paging (client side), so the response carries objects, not escaped strings.
            List<Response> items = [.. page.Items.Select(r => new Response
            {
                Id = r.Id,
                At = r.At,
                ActorUserId = r.ActorUserId,
                ActorEmail = r.ActorEmail,
                Action = r.Action,
                EntityType = r.EntityType,
                EntityId = r.EntityId,
                Before = JsonText.ParseOrNull(r.BeforeJson),
                After = JsonText.ParseOrNull(r.AfterJson)
            })];

            return new PagedList<Response> { Items = items, Page = page.Page, PageSize = page.PageSize, TotalCount = page.TotalCount };
        }

        private sealed record Row(
            Guid Id, DateTime At, Guid? ActorUserId, string? ActorEmail, string Action, string EntityType, Guid EntityId, string? BeforeJson, string? AfterJson);
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapGet("audit", async (
                string? entity,
                Guid? entityId,
                Guid? actor,
                int? page,
                int? pageSize,
                IQueryHandler<Query, PagedList<Response>> handler,
                CancellationToken cancellationToken) =>
                (await handler.Handle(new Query(entity, entityId, actor, page ?? 1, pageSize ?? DefaultPageSize), cancellationToken))
                    .Match(Results.Ok, CustomResults.Problem))
            .HasPermission(Permissions.StatsRead)
            .WithName(nameof(ListAuditLog))
            .Produces<PagedList<Response>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        }
    }
}
