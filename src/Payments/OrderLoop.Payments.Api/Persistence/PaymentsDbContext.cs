using Microsoft.EntityFrameworkCore;
using OrderLoop.Messaging;
using OrderLoop.Payments.Domain;

namespace OrderLoop.Payments.Persistence;

public sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public DbSet<Payment> Payments => Set<Payment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.ToTable("payments");
            payment.HasKey(p => p.Id);
            payment.HasIndex(p => p.OrderId).IsUnique();
            payment.Property(p => p.CustomerId).HasMaxLength(64);
            payment.Property(p => p.Amount).HasPrecision(12, 2);
            payment.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
            payment.Property(p => p.ProviderReference).HasMaxLength(64);
            payment.Property(p => p.DeclineReason).HasMaxLength(256);
        });

        modelBuilder.AddMessagingTables();
    }
}
