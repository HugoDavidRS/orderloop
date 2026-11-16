namespace OrderLoop.Orders.Domain;

/// <summary>Producto del catálogo. El precio se fija aquí, nunca lo envía el cliente.</summary>
public sealed class Product(string sku, string name, decimal price)
{
    public string Sku { get; private set; } = sku;

    public string Name { get; private set; } = name;

    public decimal Price { get; private set; } = price;

    public bool Active { get; private set; } = true;
}
