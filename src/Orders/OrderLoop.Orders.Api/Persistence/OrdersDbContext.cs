using Microsoft.EntityFrameworkCore;
using OrderLoop.Messaging;
using OrderLoop.Orders.Domain;

namespace OrderLoop.Orders.Persistence;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("orders");
            order.HasKey(o => o.Id);
            order.Property(o => o.CustomerId).HasMaxLength(64);
            order.Property(o => o.IdempotencyKey).HasMaxLength(64);
            order.HasIndex(o => o.IdempotencyKey).IsUnique();
            order.HasIndex(o => new { o.CustomerId, o.CreatedAt });
            order.Property(o => o.Total).HasPrecision(12, 2);
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(16);
            order.Property(o => o.RejectionReason).HasMaxLength(256);
            order.Property(o => o.PaymentId).HasMaxLength(64);
            order.Property(o => o.Version).IsRowVersion();
            order.Ignore(o => o.IsFinal);

            order.OwnsMany(o => o.Lines, line =>
            {
                line.ToTable("order_lines");
                line.WithOwner().HasForeignKey("OrderId");
                line.Property<int>("Id");
                line.HasKey("Id");
                line.Property(l => l.Sku).HasMaxLength(32);
                line.Property(l => l.UnitPrice).HasPrecision(12, 2);
                line.Ignore(l => l.Subtotal);
            });
            order.Navigation(o => o.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<Product>(product =>
        {
            product.ToTable("products");
            product.HasKey(p => p.Sku);
            product.Property(p => p.Sku).HasMaxLength(32);
            product.Property(p => p.Name).HasMaxLength(128);
            product.Property(p => p.Price).HasPrecision(12, 2);
            product.HasData(Catalog.Seed);
        });

        modelBuilder.AddMessagingTables();
    }
}
