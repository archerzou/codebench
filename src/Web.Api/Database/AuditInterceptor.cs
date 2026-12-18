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
/// is the signed-in user, or null for system work (seeder, background jobs). A problem's owned <c>Limits</c> are part of
/// its row (<see cref="ProblemChange"/>). Test cases deleted by the database's FK cascade aren't tracked, so slices that
/// delete a problem remove its tests through the tracker (<c>DeleteProblem</c>, <c>ArchiveProblem</c>).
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

        List<EntityEntry> entries = [.. context.ChangeTracker.Entries()];
        Dictionary<Guid, (Limits? Before, Limits? After)> limits = LimitsByProblem(entries);

        List<AuditLog> rows = [];
        foreach (EntityEntry entry in entries)
        {
            if (Describe(entry, limits) is { } row)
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

    /// <summary>A problem's owned limits as they appear in an audit row.</summary>
    private sealed record Limits(int TimeoutSeconds, int MemoryMb);

    private static Change? Describe(EntityEntry entry, Dictionary<Guid, (Limits? Before, Limits? After)> limits) => entry.Entity switch
    {
        Problem problem => ProblemChange(entry, problem.Id, limits.GetValueOrDefault(problem.Id)),
        TestCase test => Changed(entry, nameof(TestCase), test.Id),
        User user when entry.State == EntityState.Modified && entry.Property(nameof(User.Role)).IsModified =>
            new Change(AuditLog.Updated, nameof(User), user.Id,
                Serialize(new Dictionary<string, object?> { [nameof(User.Role)] = entry.Property(nameof(User.Role)).OriginalValue?.ToString() }),
                Serialize(new Dictionary<string, object?> { [nameof(User.Role)] = user.Role.ToString() })),
        _ => null
    };

    /// <summary>
    /// A problem's row, including its owned <c>Limits</c> (PR #63 review). EF replaces an owned value rather than modifying it:
    /// the old limits are a Deleted entry and the new ones an Added one, keyed by the problem's id. Re-applying the same
    /// limits is no change; a limits-only edit is still an Updated row.
    /// </summary>
    private static Change? ProblemChange(EntityEntry entry, Guid problemId, (Limits? Before, Limits? After) limits) => entry.State switch
    {
        EntityState.Added => new Change(AuditLog.Created, nameof(Problem), problemId, null,
            Serialize(With(Values(entry, original: false, changedOnly: false), limits.After))),
        EntityState.Deleted => new Change(AuditLog.Deleted, nameof(Problem), problemId,
            Serialize(With(Values(entry, original: true, changedOnly: false), limits.Before)), null),
        EntityState.Modified or EntityState.Unchanged => ProblemUpdate(entry, problemId, limits),
        _ => null
    };

    /// <summary>Changed scalar properties plus the limits when they differ; null when nothing changed.</summary>
    private static Change? ProblemUpdate(EntityEntry entry, Guid problemId, (Limits? Before, Limits? After) limits)
    {
        bool modified = entry.State == EntityState.Modified;
        Dictionary<string, object?> before = modified ? Values(entry, original: true, changedOnly: true) : [];
        Dictionary<string, object?> after = modified ? Values(entry, original: false, changedOnly: true) : [];
        if (limits.Before != limits.After)
        {
            before = With(before, limits.Before);
            after = With(after, limits.After);
        }

        return after.Count > 0 || before.Count > 0
            ? new Change(AuditLog.Updated, nameof(Problem), problemId, Serialize(before), Serialize(after))
            : null;
    }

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

    /// <summary>Old / new limits per problem id, from the owned <see cref="ProblemLimits"/> entries.</summary>
    private static Dictionary<Guid, (Limits? Before, Limits? After)> LimitsByProblem(List<EntityEntry> entries)
    {
        Dictionary<Guid, (Limits? Before, Limits? After)> result = [];
        foreach (EntityEntry entry in entries.Where(e => e.Entity is ProblemLimits))
        {
            if (entry.Properties.FirstOrDefault(p => p.Metadata.IsShadowProperty() && p.CurrentValue is Guid)?.CurrentValue is not Guid problemId)
            {
                continue;
            }

            (Limits? before, Limits? after) = result.GetValueOrDefault(problemId);
            if (entry.State is EntityState.Deleted or EntityState.Modified or EntityState.Unchanged)
            {
                before = LimitsOf(entry, original: true);
            }

            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Unchanged)
            {
                after = LimitsOf(entry, original: false);
            }

            result[problemId] = (before, after);
        }

        return result;
    }

    private static Limits LimitsOf(EntityEntry entry, bool original)
    {
        PropertyEntry timeout = entry.Property(nameof(ProblemLimits.TimeoutSeconds));
        PropertyEntry memory = entry.Property(nameof(ProblemLimits.MemoryMb));
        return new Limits(
            (int)(original ? timeout.OriginalValue : timeout.CurrentValue)!,
            (int)(original ? memory.OriginalValue : memory.CurrentValue)!);
    }

    private static Dictionary<string, object?> With(Dictionary<string, object?> values, Limits? limits)
    {
        if (limits is not null)
        {
            values[nameof(Problem.Limits)] = limits;
        }

        return values;
    }

    /// <summary>The entity's own (non-shadow) properties: the row version <c>xmin</c> and owned-type keys are shadow.</summary>
    private static Dictionary<string, object?> Values(EntityEntry entry, bool original, bool changedOnly) =>
        entry.Properties
            .Where(p => !p.Metadata.IsShadowProperty() && (!changedOnly || p.IsModified))
            .ToDictionary(p => p.Metadata.Name, p => original ? p.OriginalValue : p.CurrentValue, StringComparer.Ordinal);

    private static string Serialize(Dictionary<string, object?> values) => JsonSerializer.Serialize(values, Json);
}
