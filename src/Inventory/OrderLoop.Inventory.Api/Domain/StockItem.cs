namespace OrderLoop.Inventory.Domain;

/// <summary>
/// Existencias de un SKU. <see cref="Available"/> es lo que se puede vender; <see cref="Reserved"/>
/// está apartado para pedidos que esperan el cobro.
/// </summary>
public sealed class StockItem
{
    private StockItem()
    {
        Sku = null!;
    }

    public StockItem(string sku, int available)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        ArgumentOutOfRangeException.ThrowIfNegative(available);
        Sku = sku;
        Available = available;
    }

    public string Sku { get; private set; }

    public int Available { get; private set; }

    public int Reserved { get; private set; }

    /// <summary>Token de concurrencia optimista (<c>xmin</c>): dos reservas simultáneas del mismo SKU no pueden ganar ambas.</summary>
    public uint Version { get; private set; }

    public bool CanReserve(int quantity) => quantity > 0 && quantity <= Available;

    public void Reserve(int quantity)
    {
        if (!CanReserve(quantity))
        {
            throw new InvalidOperationException($"No hay {quantity} unidades de {Sku} (disponible {Available}).");
        }

        Available -= quantity;
        Reserved += quantity;
    }

    /// <summary>El pedido no se cobró: lo apartado vuelve a estar disponible.</summary>
    public void Release(int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantity, Reserved);
        Reserved -= quantity;
        Available += quantity;
    }

    /// <summary>El pedido se cobró: lo apartado sale del inventario.</summary>
    public void Commit(int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quantity, Reserved);
        Reserved -= quantity;
    }

    public void Restock(int available)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(available);
        Available = available;
    }
}
