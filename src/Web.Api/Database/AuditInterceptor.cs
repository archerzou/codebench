using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Web.Api.Authentication;
using Web.Api.Common;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;

namespace Web.Api.Database;

/// <summary>
/// Writes an <see cref="AuditLog"/> row for every change to a <see cref="Problem"/>, a <see cref="TestCase"/> or a
/// <see cref="User"/>'s <c>Role</c> (3A.6, guide 09 "Audit"), into the same save as the change (atomic). Before / after
/// hold the changed properties only (all of them on create / delete); the row version (<c>xmin</c>) is left out. The actor
/// is the signed-in user, or null for system work (seeder, background jobs). Not itemized: a problem's owned <c>Limits</c>
/// (EF replaces the owned value rather than modifying it; the change is still visible in the problem's next export).
/// </summary>
internal sealed class AuditInterceptor(IUserContext userContext, IDateTimeProvider clock) : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }   // "Published", not 1
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Audit(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Audit(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Audit(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        context.ChangeTracker.DetectChanges();
        Guid? actor = userContext.TryGetUserId(out Guid userId) ? userId : null;
        DateTime now = clock.UtcNow;

        List<AuditLog> rows = [];
        foreach (EntityEntry entry in context.ChangeTracker.Entries().ToList())
        {
            if (Describe(entry) is { } row)
            {
                rows.Add(AuditLog.Record(actor, row.Action, row.EntityType, row.EntityId, row.Before, row.After, now));
            }
        }

        if (rows.Count > 0)
        {
            context.Set<AuditLog>().AddRange(rows);
        }
    }

    private sealed record Change(string Action, string EntityType, Guid EntityId, string? Before, string? After);

    private static Change? Describe(EntityEntry entry) => entry.Entity switch
    {
        Problem problem => Changed(entry, nameof(Problem), problem.Id),
        TestCase test => Changed(entry, nameof(TestCase), test.Id),
        User user when entry.State == EntityState.Modified && entry.Property(nameof(User.Role)).IsModified =>
            new Change(AuditLog.Updated, nameof(User), user.Id,
                Serialize(new Dictionary<string, object?> { [nameof(User.Role)] = entry.Property(nameof(User.Role)).OriginalValue?.ToString() }),
                Serialize(new Dictionary<string, object?> { [nameof(User.Role)] = user.Role.ToString() })),
        _ => null
    };

    private static Change? Changed(EntityEntry entry, string entityType, Guid entityId) => entry.State switch
    {
        EntityState.Added => new Change(AuditLog.Created, entityType, entityId, null, Serialize(Values(entry, original: false, changedOnly: false))),
        EntityState.Deleted => new Change(AuditLog.Deleted, entityType, entityId, Serialize(Values(entry, original: true, changedOnly: false)), null),
        EntityState.Modified when Values(entry, original: false, changedOnly: true).Count > 0 =>
            new Change(AuditLog.Updated, entityType, entityId,
                Serialize(Values(entry, original: true, changedOnly: true)),
                Serialize(Values(entry, original: false, changedOnly: true))),
        _ => null
    };

    /// <summary>The entity's own (non-shadow) properties: the row version <c>xmin</c> and owned-type keys are shadow.</summary>
    private static Dictionary<string, object?> Values(EntityEntry entry, bool original, bool changedOnly) =>
        entry.Properties
            .Where(p => !p.Metadata.IsShadowProperty() && (!changedOnly || p.IsModified))
            .ToDictionary(p => p.Metadata.Name, p => original ? p.OriginalValue : p.CurrentValue, StringComparer.Ordinal);

    private static string Serialize(Dictionary<string, object?> values) => JsonSerializer.Serialize(values, Json);
}
