namespace CodeBench.Worker.Common;

/// <summary>The worker's own clock (DM-04): it references no API code (AR-02/AR-06), so it doesn't share the API's.</summary>
public interface IDateTimeProvider
{
    DateTime UtcNow { get; }
}
