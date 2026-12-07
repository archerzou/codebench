namespace Web.Api.Features.Progress;

/// <summary>HybridCache keys owned by the Progress feature (QY-05).</summary>
public static class ProgressCacheKeys
{
    /// <summary>A learner's progress summary (read by <c>GetProgress</c>, Phase 7). Invalidated by the results consumer.</summary>
    public static string ForUser(Guid userId) => $"progress:{userId}";
}
