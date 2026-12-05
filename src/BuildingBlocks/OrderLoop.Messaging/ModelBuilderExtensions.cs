using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using OrderLoop.Messaging.Inbox;
using OrderLoop.Messaging.Outbox;

namespace OrderLoop.Messaging;

public static class ModelBuilderExtensions
{
    public const string OutboxTable = "outbox_messages";
    public const string InboxTable = "inbox_messages";

    /// <summary>Agrega las tablas de outbox e inbox al modelo del servicio.</summary>
    public static ModelBuilder AddMessagingTables(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<OutboxMessage>(outbox =>
        {
            outbox.ToTable(OutboxTable);
            outbox.HasKey(m => m.Id);
            outbox.Property(m => m.Type).HasMaxLength(64);
            outbox.Property(m => m.Payload).HasColumnType("jsonb");
            outbox.Property(m => m.Headers)
                .HasColumnType("jsonb")
                .HasConversion(
                    h => JsonSerializer.Serialize(h, (JsonSerializerOptions?)null),
                    json => JsonSerializer.Deserialize<Dictionary<string, string>>(json, (JsonSerializerOptions?)null) ?? new Dictionary<string, string>(),
                    new ValueComparer<Dictionary<string, string>>(
                        (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
                        h => h.Aggregate(0, (acc, kv) => HashCode.Combine(acc, kv.Key, kv.Value)),
                        h => new Dictionary<string, string>(h)));
            outbox.Property(m => m.LastError).HasMaxLength(512);

            // Índice parcial: el despachador solo busca lo que falta por publicar.
            outbox.HasIndex(m => m.OccurredAt).HasFilter("published_at IS NULL").HasDatabaseName("ix_outbox_pending");
        });

        modelBuilder.Entity<InboxMessage>(inbox =>
        {
            inbox.ToTable(InboxTable);
            inbox.HasKey(m => new { m.MessageId, m.Handler });
            inbox.Property(m => m.Handler).HasMaxLength(128);
        });

        return modelBuilder;
    }
}
