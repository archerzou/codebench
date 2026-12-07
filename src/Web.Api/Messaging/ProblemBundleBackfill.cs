namespace Web.Api.Messaging;

/// <summary>
/// At API start, writes any missing problem bundle (2.4.2): problems seeded before bundles existed, or whose bundle
/// write failed because NATS wasn't reachable during <c>--seed</c>. Background + retry (<see cref="StartupRetry"/>), so
/// neither NATS nor a slow database at boot stops the API. Writing is idempotent: present keys are left alone (MQ-06).
/// </summary>
internal sealed class ProblemBundleBackfill(IServiceScopeFactory scopeFactory, ILogger<ProblemBundleBackfill> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        StartupRetry.RunAsync("Problem bundle back-fill", BackfillAsync, logger, stoppingToken);

    private async Task BackfillAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        IReadOnlyList<string> written = await scope.ServiceProvider.GetRequiredService<ProblemBundlePublisher>()
            .BackfillAsync(cancellationToken);

        logger.LogInformation(
            "Problem bundles back-filled: {Count} written [{BundleKeys}]", written.Count, string.Join(", ", written));
    }
}
