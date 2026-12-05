using Microsoft.EntityFrameworkCore;
using OrderLoop.Inventory.Domain;
using OrderLoop.Messaging;

namespace OrderLoop.Inventory.Persistence;

public sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<StockItem> Stock => Set<StockItem>();

    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StockItem>(item =>
        {
            item.ToTable("stock_items", t =>
            {
                t.HasCheckConstraint("ck_stock_available_non_negative", "available >= 0");
                t.HasCheckConstraint("ck_stock_reserved_non_negative", "reserved >= 0");
            });
            item.HasKey(s => s.Sku);
            item.Property(s => s.Sku).HasMaxLength(32);
            item.Property(s => s.Version).IsRowVersion();
            item.HasData(
                new { Sku = "TEC-001", Available = 50, Reserved = 0 },
                new { Sku = "MOU-002", Available = 100, Reserved = 0 },
                new { Sku = "MON-003", Available = 10, Reserved = 0 },
                new { Sku = "AUD-004", Available = 25, Reserved = 0 },
                new { Sku = "CAM-005", Available = 40, Reserved = 0 },
                new { Sku = "LAP-006", Available = 3, Reserved = 0 });
        });

        modelBuilder.Entity<Reservation>(reservation =>
        {
            reservation.ToTable("reservations");
            reservation.HasKey(r => r.OrderId);
            reservation.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
            reservation.OwnsMany(r => r.Lines, line =>
            {
                line.ToTable("reservation_lines");
                line.WithOwner().HasForeignKey("OrderId");
                line.Property<int>("Id");
                line.HasKey("Id");
                line.Property(l => l.Sku).HasMaxLength(32);
            });
            reservation.Navigation(r => r.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.AddMessagingTables();
    }
}
