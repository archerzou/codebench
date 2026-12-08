using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Submissions;

namespace Web.Api.BackgroundJobs;

/// <summary>
/// The safety net for grading that never comes back: every minute, Pending/Running submissions older than
/// <see cref="StaleSubmissionsOptions.AfterMinutes"/> (15 min) are marked <c>Failed</c>. Without it a lost job (JOBS
/// expires after 1 h, a worker crash) or a result that exhausted its redeliveries (<c>GradeResultConsumer</c>,
/// MaxDeliver) would stay Pending forever — and two such Submits block the user (in-flight cap, 2.2). Runs after the
/// fact, so it also works when the failure was a database outage. A result arriving later finds the submission final
/// and is acked without changes (MQ-03); the <c>xmin</c> token makes a result racing the sweep lose cleanly.
/// </summary>
internal sealed class StaleSubmissionsBackgroundService(
    IServiceScopeFactory scopeFactory,
    IDateTimeProvider clock,
    IOptions<StaleSubmissionsOptions> options,
    ILogger<StaleSubmissionsBackgroundService> logger)
    : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    internal const int BatchSize = 100;

    /// <summary>Fails up to <see cref="BatchSize"/> stale submissions; returns how many.</summary>
    internal async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        DateTime now = clock.UtcNow;
        DateTime cutoff = now.AddMinutes(-options.Value.AfterMinutes);
        List<Submission> stale = await db.Submissions
            .Where(s => (s.Status == SubmissionStatus.Pending || s.Status == SubmissionStatus.Running) && s.CreatedAt < cutoff)
            .OrderBy(s => s.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        foreach (Submission submission in stale)
        {
            submission.MarkFailed(now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // A result was recorded for one of them meanwhile (it wins); the rest are picked up on the next tick.
            logger.LogInformation(exception, "Stale-submission sweep lost a race with a grading result; retrying next tick");
            return 0;
        }

        if (stale.Count > 0)
        {
            logger.LogWarning(
                "Failed {Count} submissions stuck in Pending/Running for over {Minutes} min [{SubmissionIds}]",
                stale.Count, options.Value.AfterMinutes, string.Join(", ", stale.Select(s => s.Id)));
        }

        return stale.Count;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("Stale-submission sweep disabled ({Setting} = false)", $"{StaleSubmissionsOptions.SectionName}:Enabled");
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Database down: log and try again next minute; the sweep is idempotent.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogError(exception, "Stale-submission sweep failed");
            }
        }
    }
}
