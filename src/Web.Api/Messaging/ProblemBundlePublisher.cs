using System.Text.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using NATS.Client.ObjectStore;
using NATS.Client.ObjectStore.Models;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Problems;

namespace Web.Api.Messaging;

/// <summary>
/// Writes a problem's current published version to the object store as <c>{slug}/v{version}</c> (2.4, guide 09,
/// ADR 0005) — the only way graders get tests, hidden ones included (and the reference, when a test needs it). A key is <b>never overwritten</b> (MQ-06): a
/// published version's content is immutable (DM-08), so an existing key already holds this exact bundle. Creates the
/// bucket if needed, so it also works in the one-shot <c>--seed</c> run, where <see cref="JetStreamSetup"/> doesn't.
/// Callers: the seeder, <see cref="ProblemBundleBackfill"/> at start-up, and the admin slices <c>ValidateProblem</c> (a
/// draft's content-addressed validation bundle) and <c>PublishProblem</c> (<see cref="PublishNewVersionAsync"/>), 3A.4.
/// </summary>
internal sealed class ProblemBundlePublisher(
    ApplicationDbContext db,
    INatsObjContext objectStore,
    ILogger<ProblemBundlePublisher> logger)
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    /// <summary>The bundle's key, and whether this call wrote it (false: it was already there).</summary>
    public sealed record PublishedBundle(string Key, bool Written);

    /// <summary>Publishes the bundle of a Published (or Archived) problem's current version.</summary>
    public async Task<PublishedBundle> PublishAsync(Guid problemId, CancellationToken cancellationToken)
    {
        Problem problem = await db.Problems.AsNoTracking().SingleAsync(p => p.Id == problemId, cancellationToken);
        if (problem.Status == ProblemStatus.Draft)
        {
            throw new InvalidOperationException($"Problem '{problem.Slug}' is a draft; only published versions have bundles.");
        }

        List<TestCase> tests = await db.TestCases.AsNoTracking()
            .Where(t => t.ProblemId == problemId)
            .OrderBy(t => t.Order)
            .ToListAsync(cancellationToken);

        ProblemBundle bundle = Build(problem, tests);
        return await WriteIfAbsentAsync(bundle, Buckets.ProblemBundleKey(bundle.Slug, bundle.Version), cancellationToken);
    }

    /// <summary>
    /// <c>PublishProblem</c> (3A.4), inside its transaction, <b>before</b> the commit: writes the bundle of the version being
    /// published, so a NATS failure aborts the publish instead of leaving a live version without a bundle. An existing key
    /// is <b>replaced</b> here (the one MQ-06 exception): that version has never been committed as Published — a later
    /// publish always takes the next number — so the key can only be left over from an attempt that rolled back, and no
    /// submission can have used it.
    /// </summary>
    public async Task<string> PublishNewVersionAsync(Guid problemId, CancellationToken cancellationToken)
    {
        Problem problem = await db.Problems.AsNoTracking().SingleAsync(p => p.Id == problemId, cancellationToken);
        if (problem.Status != ProblemStatus.Published)
        {
            throw new InvalidOperationException($"Problem '{problem.Slug}' is {problem.Status}; only a version being published gets a new bundle.");
        }

        List<TestCase> tests = await db.TestCases.AsNoTracking()
            .Where(t => t.ProblemId == problemId)
            .OrderBy(t => t.Order)
            .ToListAsync(cancellationToken);

        ProblemBundle bundle = Build(problem, tests);
        string key = Buckets.ProblemBundleKey(bundle.Slug, bundle.Version);
        INatsObjStore store = await objectStore.CreateObjectStoreAsync(JetStreamSetup.ProblemBundlesBucket(), cancellationToken);
        await store.PutAsync(key, Serialize(bundle), cancellationToken);
        logger.LogInformation("Problem bundle {BundleKey} written for publish ({TestCount} tests)", key, bundle.Tests.Count);
        return key;
    }

    /// <summary>
    /// A draft's bundle for a validation run (3A.4) under its content-addressed key (<see cref="Buckets.ValidationBundleKey"/>):
    /// the same key always holds the same bytes, so an existing one is kept.
    /// </summary>
    public Task<PublishedBundle> PublishValidationBundleAsync(ProblemBundle bundle, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        return WriteIfAbsentAsync(bundle, key, cancellationToken);
    }

    /// <summary>
    /// Ensures every non-draft problem's current version has its bundle — problems seeded before bundles existed, and any
    /// whose write failed earlier (NATS down). Returns the keys written now.
    /// </summary>
    public async Task<IReadOnlyList<string>> BackfillAsync(CancellationToken cancellationToken)
    {
        List<Guid> problemIds = await db.Problems.AsNoTracking()
            .Where(p => p.Status != ProblemStatus.Draft)
            .OrderBy(p => p.Slug)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        List<string> written = [];
        foreach (Guid problemId in problemIds)
        {
            PublishedBundle bundle = await PublishAsync(problemId, cancellationToken);
            if (bundle.Written)
            {
                written.Add(bundle.Key);
            }
        }

        return written;
    }

    /// <summary>
    /// The bundle for <paramref name="problem"/>'s current version. The reference solution is included only when a test's
    /// expected value is <c>{"$ref": "reference"}</c> — the sandbox computes those expectations by running it (guide 09).
    /// Like hidden tests, it travels only to the sandbox, never to a browser.
    /// </summary>
    internal static ProblemBundle Build(Problem problem, IReadOnlyList<TestCase> tests)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(tests);

        return new ProblemBundle(
            problem.Slug,
            problem.Version,
            problem.GraderKind.ToWireName(),
            problem.Signature,
            new BundleLimits(problem.Limits.TimeoutSeconds, problem.Limits.MemoryMb),
            [.. tests.OrderBy(t => t.Order).Select(t => new BundleTest(
                t.Name,
                t.IsHidden,
                JsonText.Parse(t.ArgsJson),
                JsonText.ParseOrNull(t.ExpectedJson),
                t.ExpectedException,
                JsonNamingPolicy.CamelCase.ConvertName(t.Compare.ToString()),
                t.TimeBudgetMs,
                t.AllocBudgetBytes))],
            problem.Schema,
            problem.SeedSql,
            problem.Model,
            JsonText.ParseOrNull(problem.PlanRulesJson),
            JsonText.ParseOrNull(problem.MetricsJson),
            tests.Any(t => IsReferenceExpectation(t.ExpectedJson)) ? problem.ReferenceSolution : null);
    }

    /// <summary><c>{"$ref": "reference"}</c>: "run the reference solution on the same input" (guide 09).</summary>
    internal static bool IsReferenceExpectation(string? expectedJson)
    {
        if (string.IsNullOrWhiteSpace(expectedJson))
        {
            return false;
        }

        JsonElement expected = JsonText.Parse(expectedJson);
        return expected.ValueKind == JsonValueKind.Object
               && expected.TryGetProperty("$ref", out JsonElement target)
               && target.ValueKind == JsonValueKind.String
               && target.GetString() == "reference";
    }

    /// <summary>camelCase JSON, the same wire format as the outbox payloads.</summary>
    internal static byte[] Serialize(ProblemBundle bundle) => JsonSerializer.SerializeToUtf8Bytes(bundle, WireJson);

    private async Task<PublishedBundle> WriteIfAbsentAsync(ProblemBundle bundle, string key, CancellationToken cancellationToken)
    {
        INatsObjStore store = await objectStore.CreateObjectStoreAsync(JetStreamSetup.ProblemBundlesBucket(), cancellationToken);

        try
        {
            ObjectMetadata existing = await store.GetInfoAsync(key, cancellationToken: cancellationToken);
            logger.LogDebug("Problem bundle {BundleKey} already present ({Size} bytes); never overwritten", key, existing.Size);
            return new PublishedBundle(key, Written: false);
        }
        catch (NatsObjNotFoundException)
        {
            // Absent: write it below.
        }

        await store.PutAsync(key, Serialize(bundle), cancellationToken);
        logger.LogInformation("Problem bundle {BundleKey} written ({TestCount} tests)", key, bundle.Tests.Count);
        return new PublishedBundle(key, Written: true);
    }
}
