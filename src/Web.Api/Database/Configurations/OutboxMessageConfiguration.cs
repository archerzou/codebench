using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Web.Api.Messaging;

namespace Web.Api.Database.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(m => m.Id);

        builder.Property(m => m.Type).HasMaxLength(OutboxMessage.MaxTypeLength).IsRequired();
        builder.Property(m => m.Payload).HasColumnType("jsonb").IsRequired();
        builder.Property(m => m.Error).HasMaxLength(OutboxMessage.MaxErrorLength);

        // Partial index on the unprocessed rows only (DM-03): the publisher's
        // "WHERE processed_at IS NULL ORDER BY occurred_at LIMIT n FOR UPDATE SKIP LOCKED" (MQ-04) stays an index scan
        // however large the processed history grows. Keyed by occurred_at - the column the publisher orders by.
        builder.HasIndex(m => m.OccurredAt)
            .HasDatabaseName("ix_outbox_messages_unprocessed")
            .HasFilter("processed_at IS NULL");
    }
}
