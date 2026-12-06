using System.Text.Json;
using Web.Api.Common;

namespace Web.Api.Messaging;

/// <summary>
/// Transactional outbox row (ADR 0003, MQ-01): written in the same <c>SaveChangesAsync</c> as the change that caused it
/// (e.g. a <c>Submission</c>), published to NATS later by the outbox publisher. <see cref="Type"/> is the NATS subject
/// (<c>CodeBench.Contracts.Subjects</c>); <see cref="Id"/> doubles as the JetStream <c>MsgId</c> for de-duplication (MQ-02).
/// </summary>
public sealed class OutboxMessage : Entity
{
    public const int MaxTypeLength = 200;

    /// <summary>Last publish error kept for diagnosis; the column has the same limit.</summary>
    public const int MaxErrorLength = 4_000;

    /// <summary>camelCase JSON, the shape the worker reads (System.Text.Json web defaults).</summary>
    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    private OutboxMessage()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The NATS subject to publish to, e.g. <c>jobs.submissions.created</c>.</summary>
    public string Type { get; private set; } = string.Empty;

    public string Payload { get; private set; } = "{}";

    public DateTime OccurredAt { get; private set; }

    /// <summary>Null until published; the publisher only reads unprocessed rows (partial index).</summary>
    public DateTime? ProcessedAt { get; private set; }

    public string? Error { get; private set; }

    public static OutboxMessage Create<TPayload>(string type, TPayload payload, DateTime occurredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(type.Length, MaxTypeLength);
        ArgumentNullException.ThrowIfNull(payload);

        return new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            Type = type,
            Payload = JsonSerializer.Serialize(payload, PayloadJson),
            OccurredAt = occurredAt
        };
    }

    /// <summary>Published and acknowledged by JetStream. Idempotent: the first processed time wins.</summary>
    public void MarkProcessed(DateTime processedAt)
    {
        ProcessedAt ??= processedAt;
        Error = null;
    }

    /// <summary>A publish attempt failed; the row stays unprocessed so the next pass retries it.</summary>
    public void RecordFailure(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        Error = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
    }
}
