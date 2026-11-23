namespace OrderLoop.Inventory.Domain;

public enum ReservationStatus
{
    Reserved,
    Released,
    Committed,
}

public sealed record ReservationLine(string Sku, int Quantity);

/// <summary>Lo que se apartó para un pedido. Una por pedido: el OrderId es la llave.</summary>
public sealed class Reservation
{
    private readonly List<ReservationLine> _lines = [];

    private Reservation()
    {
    }

    public Guid OrderId { get; private set; }

    public ReservationStatus Status { get; private set; }

    public IReadOnlyList<ReservationLine> Lines => _lines;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Reservation Create(Guid orderId, IEnumerable<ReservationLine> lines, DateTimeOffset now)
    {
        var reservation = new Reservation
        {
            OrderId = orderId,
            Status = ReservationStatus.Reserved,
            CreatedAt = now,
            UpdatedAt = now,
        };
        reservation._lines.AddRange(lines);
        return reservation;
    }

    /// <summary>Devuelve false si la reserva ya no estaba activa (evento repetido o tardío).</summary>
    public bool Release(IReadOnlyDictionary<string, StockItem> stock, DateTimeOffset now) =>
        Finish(ReservationStatus.Released, stock, (item, qty) => item.Release(qty), now);

    public bool Commit(IReadOnlyDictionary<string, StockItem> stock, DateTimeOffset now) =>
        Finish(ReservationStatus.Committed, stock, (item, qty) => item.Commit(qty), now);

    private bool Finish(ReservationStatus next, IReadOnlyDictionary<string, StockItem> stock, Action<StockItem, int> apply, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stock);
        if (Status != ReservationStatus.Reserved)
        {
            return false;
        }

        foreach (var line in _lines)
        {
            apply(stock[line.Sku], line.Quantity);
        }

        Status = next;
        UpdatedAt = now;
        return true;
    }
}
