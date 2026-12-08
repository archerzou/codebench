namespace Web.Api.BackgroundJobs;

/// <summary>
/// <c>StaleSubmissions</c> settings for <see cref="StaleSubmissionsBackgroundService"/>. <see cref="Enabled"/> turns the
/// periodic sweep off (the shared integration-test host does, and runs <c>SweepAsync</c> itself).
/// </summary>
public sealed class StaleSubmissionsOptions
{
    public const string SectionName = "StaleSubmissions";

    public bool Enabled { get; init; } = true;

    /// <summary>A Pending/Running submission older than this is failed. Grading takes seconds; this is the safety net.</summary>
    public int AfterMinutes { get; init; } = 15;
}
