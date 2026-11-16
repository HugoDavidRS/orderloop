namespace OrderLoop.Orders.Domain;

public sealed class OrderLine
{
    private OrderLine()
    {
        Sku = null!;
    }

    public OrderLine(string sku, int quantity, decimal unitPrice)
    {
        if (quantity <= 0)
        {
            throw new DomainException($"La cantidad de {sku} debe ser mayor que cero.");
        }

        if (unitPrice <= 0)
        {
            throw new DomainException($"El precio de {sku} debe ser mayor que cero.");
        }

        Sku = sku;
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    public string Sku { get; private set; }

    public int Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal Subtotal => Quantity * UnitPrice;
}
