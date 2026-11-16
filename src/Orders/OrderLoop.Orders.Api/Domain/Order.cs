namespace OrderLoop.Orders.Domain;

/// <summary>
/// Agregado raíz del servicio de pedidos. Las transiciones devuelven <c>false</c> cuando el
/// evento ya no aplica (duplicado o fuera de orden) para que el consumidor lo ignore sin error.
/// </summary>
public sealed class Order
{
    public const int MaxLines = 20;

    private readonly List<OrderLine> _lines = [];

    private Order()
    {
        CustomerId = null!;
    }

    public Guid Id { get; private set; }

    public string CustomerId { get; private set; }

    public string? IdempotencyKey { get; private set; }

    public IReadOnlyList<OrderLine> Lines => _lines;

    public decimal Total { get; private set; }

    public OrderStatus Status { get; private set; }

    public string? RejectionReason { get; private set; }

    public string? PaymentId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Token de concurrencia optimista (columna de sistema <c>xmin</c>).</summary>
    public uint Version { get; private set; }

    public bool IsFinal => Status is OrderStatus.Confirmed or OrderStatus.Rejected;

    public static Order Place(
        Guid id,
        string customerId,
        IEnumerable<OrderLine> lines,
        string? idempotencyKey,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(customerId);
        ArgumentNullException.ThrowIfNull(lines);

        var order = new Order
        {
            Id = id,
            CustomerId = customerId,
            IdempotencyKey = idempotencyKey,
            Status = OrderStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // Dos líneas con el mismo SKU se fusionan: el inventario reserva por SKU.
        foreach (var group in lines.GroupBy(l => l.Sku, StringComparer.Ordinal))
        {
            order._lines.Add(new OrderLine(group.Key, group.Sum(l => l.Quantity), group.First().UnitPrice));
        }

        if (order._lines.Count == 0)
        {
            throw new DomainException("El pedido debe tener al menos una línea.");
        }

        if (order._lines.Count > MaxLines)
        {
            throw new DomainException($"El pedido no puede tener más de {MaxLines} productos distintos.");
        }

        order.Total = order._lines.Sum(l => l.Subtotal);
        return order;
    }

    public bool MarkStockReserved(DateTimeOffset now)
    {
        if (Status != OrderStatus.Pending)
        {
            return false;
        }

        Status = OrderStatus.StockReserved;
        UpdatedAt = now;
        return true;
    }

    /// <summary>
    /// Confirma el pedido. Se acepta desde <see cref="OrderStatus.Pending"/> porque, tras un
    /// reintento, el cobro puede llegar antes que el aviso de reserva.
    /// </summary>
    public bool Confirm(string paymentId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentId);
        if (IsFinal)
        {
            return false;
        }

        Status = OrderStatus.Confirmed;
        PaymentId = paymentId;
        UpdatedAt = now;
        return true;
    }

    public bool Reject(string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (IsFinal)
        {
            return false;
        }

        Status = OrderStatus.Rejected;
        RejectionReason = reason;
        UpdatedAt = now;
        return true;
    }
}
