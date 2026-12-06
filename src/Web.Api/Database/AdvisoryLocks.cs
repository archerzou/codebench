using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Web.Api.Database;

/// <summary>
/// Postgres advisory locks for "check, then insert" rules that a unique index can't express (e.g. at most N Submits in
/// flight per user). The lock is transaction-scoped (<c>pg_advisory_xact_lock</c>): it is held until the surrounding
/// transaction commits or rolls back, so a competing request waits, then sees the committed rows.
/// </summary>
internal static class AdvisoryLocks
{
    /// <summary>
    /// Blocks until this transaction holds the lock for <paramref name="key"/> (hashed to 64 bits; a collision only makes
    /// two unrelated keys wait for each other). Requires an open transaction.
    /// </summary>
    public static async Task AcquireForTransactionAsync(this DatabaseFacade database, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        // EF InMemory (handler unit tests) runs no SQL and has no concurrent writers; Postgres is the only real provider.
        if (!database.IsNpgsql())
        {
            return;
        }

        if (database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A transaction-scoped advisory lock needs an open transaction.");
        }

        await database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}
