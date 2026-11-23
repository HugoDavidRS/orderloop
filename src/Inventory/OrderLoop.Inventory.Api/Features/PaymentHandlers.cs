using Microsoft.EntityFrameworkCore;
using OrderLoop.Contracts;
using OrderLoop.Inventory.Domain;
using OrderLoop.Inventory.Persistence;
using OrderLoop.Messaging;

namespace OrderLoop.Inventory.Features;

/// <summary>Cobro rechazado: la compensación de la saga devuelve lo apartado.</summary>
internal sealed class PaymentDeclinedHandler(InventoryDbContext db, TimeProvider clock) : IIntegrationEventHandler<PaymentDeclined>
{
    public Task HandleAsync(PaymentDeclined message, CancellationToken ct) =>
        ReservationActions.FinishAsync(db, message.OrderId, (r, stock) => r.Release(stock, clock.GetUtcNow()), ct);
}

/// <summary>Cobro aplicado: lo apartado sale definitivamente del inventario.</summary>
internal sealed class PaymentCapturedHandler(InventoryDbContext db, TimeProvider clock) : IIntegrationEventHandler<PaymentCaptured>
{
    public Task HandleAsync(PaymentCaptured message, CancellationToken ct) =>
        ReservationActions.FinishAsync(db, message.OrderId, (r, stock) => r.Commit(stock, clock.GetUtcNow()), ct);
}

internal static class ReservationActions
{
    public static async Task FinishAsync(
        InventoryDbContext db,
        Guid orderId,
        Func<Reservation, IReadOnlyDictionary<string, StockItem>, bool> action,
        CancellationToken ct)
    {
        var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == orderId, ct);
        if (reservation is null)
        {
            // Pagos solo cobra pedidos con reserva, así que esto indica un mensaje fuera de lugar.
            throw new InvalidOperationException($"No hay reserva para el pedido {orderId}.");
        }

        var skus = reservation.Lines.Select(l => l.Sku).ToList();
        var stock = await db.Stock.Where(s => skus.Contains(s.Sku)).ToDictionaryAsync(s => s.Sku, ct);
        action(reservation, stock);
    }
}
