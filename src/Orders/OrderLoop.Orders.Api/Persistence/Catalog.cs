using OrderLoop.Orders.Domain;

namespace OrderLoop.Orders.Persistence;

/// <summary>Catálogo inicial. Los mismos SKU existen con existencias en el servicio de inventario.</summary>
internal static class Catalog
{
    public static readonly Product[] Seed =
    [
        new("TEC-001", "Teclado mecánico 75 %", 1299.00m),
        new("MOU-002", "Mouse inalámbrico", 549.00m),
        new("MON-003", "Monitor 27 in 1440p", 5899.00m),
        new("AUD-004", "Audífonos con cancelación de ruido", 3499.00m),
        new("CAM-005", "Cámara web 1080p", 899.00m),
        new("LAP-006", "Laptop 14 in 32 GB", 24999.00m),
    ];
}
