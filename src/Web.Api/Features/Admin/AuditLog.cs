using Web.Api.Common;

namespace Web.Api.Features.Admin;

/// <summary>
/// Who changed what, when (3A.6, guide 09 "Audit"): one row per changed <c>Problem</c>, <c>TestCase</c> or <c>User.Role</c>,
/// written by <c>AuditInterceptor</c> in the <b>same</b> <c>SaveChangesAsync</c> as the change, so a change without its row
/// (or the other way round) can't be committed. Before/after hold only the changed properties (all of them for a create
/// or delete). Admin-only data: it can contain reference solutions and hidden tests.
/// <para>
/// No <c>Created</c> domain event (a deliberate exception to the entity-factory convention, PR #63 review): the rows are
/// created by the interceptor <b>during</b> the save, after <c>ApplicationDbContext</c> has already collected that save's
/// events, so an event raised here would never be dispatched — and the audit row is itself the record of the change.
/// </para>
/// </summary>
public sealed class AuditLog : Entity
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";

    private AuditLog()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The signed-in user who caused it; null for system work (seeding, background jobs).</summary>
    public Guid? ActorUserId { get; private set; }

    /// <summary><see cref="Created"/>, <see cref="Updated"/> or <see cref="Deleted"/>.</summary>
    public string Action { get; private set; } = string.Empty;

    /// <summary>The entity's CLR name: <c>Problem</c>, <c>TestCase</c>, <c>User</c>.</summary>
    public string EntityType { get; private set; } = string.Empty;

    public Guid EntityId { get; private set; }

    /// <summary>JSON object of the changed properties before; null for a create.</summary>
    public string? BeforeJson { get; private set; }

    /// <summary>JSON object of the changed properties after; null for a delete.</summary>
    public string? AfterJson { get; private set; }

    public DateTime At { get; private set; }

    public static AuditLog Record(
        Guid? actorUserId, string action, string entityType, Guid entityId, string? beforeJson, string? afterJson, DateTime at)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);

        return new AuditLog
        {
            Id = Guid.CreateVersion7(),
            ActorUserId = actorUserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            At = at
        };
    }
}
