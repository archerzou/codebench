namespace Web.Api.Messaging;

/// <summary>
/// Runs a start-up step that depends on NATS until it succeeds, with exponential backoff (1 s → 30 s). Used by hosted
/// services that must not crash the host when NATS isn't reachable yet (<see cref="JetStreamSetup"/>,
/// <see cref="ProblemBundleBackfill"/>): <c>/health</c> reports the outage meanwhile.
/// </summary>
internal static class StartupRetry
{
    internal static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    /// <returns><c>true</c> once <paramref name="attempt"/> succeeded; <c>false</c> if the host stopped first.</returns>
    public static async Task<bool> RunAsync(
        string operation,
        Func<CancellationToken, Task> attempt,
        ILogger logger,
        CancellationToken stoppingToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(logger);

        TimeSpan delay = FirstDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await attempt(stoppingToken);
                return true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
#pragma warning disable CA1031 // NATS down or not ready yet: any failure is retried with backoff, never crashes the host
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogWarning(exception, "{Operation} failed; retrying in {RetryDelay}", operation, delay);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxDelay.Ticks));
        }

        return false;
    }
}
