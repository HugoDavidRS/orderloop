using Microsoft.EntityFrameworkCore;
using OrderLoop.Contracts;
using OrderLoop.Inventory.Domain;
using OrderLoop.Inventory.Persistence;
using OrderLoop.Messaging;
using OrderLoop.Messaging.Outbox;

namespace OrderLoop.Inventory.Features;

/// <summary>
/// Aparta todas las líneas o ninguna. Si dos pedidos compiten por las últimas unidades, el
/// segundo en guardar recibe un conflicto de concurrencia (xmin), el consumidor reintenta y en el
/// reintento ya ve las existencias actualizadas.
/// </summary>
internal sealed partial class OrderPlacedHandler(
    InventoryDbContext db,
    IOutbox outbox,
    TimeProvider clock,
    ILogger<OrderPlacedHandler> logger) : IIntegrationEventHandler<OrderPlaced>
{
    public async Task HandleAsync(OrderPlaced message, CancellationToken ct)
    {
        if (await db.Reservations.AnyAsync(r => r.OrderId == message.OrderId, ct))
        {
            return;
        }

        var skus = message.Lines.Select(l => l.Sku).ToList();
        var stock = await db.Stock.Where(s => skus.Contains(s.Sku)).ToDictionaryAsync(s => s.Sku, ct);

        var shortages = message.Lines
            .Where(l => !stock.TryGetValue(l.Sku, out var item) || !item.CanReserve(l.Quantity))
            .Select(l => $"{l.Sku} (pedido {l.Quantity}, disponible {(stock.TryGetValue(l.Sku, out var item) ? item.Available : 0)})")
            .ToList();

        var now = clock.GetUtcNow();
        if (shortages.Count > 0)
        {
            var reason = $"Sin existencias suficientes: {string.Join("; ", shortages)}";
            LogRejected(logger, message.OrderId, reason);
            outbox.Enqueue(new StockRejected(Guid.CreateVersion7(), now, message.OrderId, reason));
            return;
        }

        foreach (var line in message.Lines)
        {
            stock[line.Sku].Reserve(line.Quantity);
        }

        db.Reservations.Add(Reservation.Create(message.OrderId, message.Lines.Select(l => new ReservationLine(l.Sku, l.Quantity)), now));
        outbox.Enqueue(new StockReserved(Guid.CreateVersion7(), now, message.OrderId, message.CustomerId, message.Total));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pedido {OrderId} rechazado: {Reason}")]
    private static partial void LogRejected(ILogger logger, Guid orderId, string reason);
}
