namespace Web.Api.Messaging;

/// <summary>
/// <c>Outbox</c> settings. <see cref="Enabled"/> turns the background <see cref="OutboxPublisher"/> loop off — e.g. for
/// an instance that should only serve requests, or the shared integration-test host, which drives batches itself.
/// Rows are still written; they publish once any enabled instance runs.
/// </summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public bool Enabled { get; init; } = true;
}
