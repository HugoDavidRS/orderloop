using Microsoft.EntityFrameworkCore;
using OrderLoop.Contracts;
using OrderLoop.Messaging;
using OrderLoop.Messaging.Outbox;
using OrderLoop.Payments.Domain;
using OrderLoop.Payments.Persistence;

namespace OrderLoop.Payments.Features;

/// <summary>Con el inventario apartado, intenta el cobro y publica el resultado.</summary>
internal sealed partial class StockReservedHandler(
    PaymentsDbContext db,
    IPaymentGateway gateway,
    IOutbox outbox,
    TimeProvider clock,
    ILogger<StockReservedHandler> logger) : IIntegrationEventHandler<StockReserved>
{
    public async Task HandleAsync(StockReserved message, CancellationToken ct)
    {
        if (await db.Payments.AnyAsync(p => p.OrderId == message.OrderId, ct))
        {
            return;
        }

        // La llave de idempotencia es el pedido: si este manejador se reintenta después de que
        // la pasarela cobró, la pasarela devuelve el mismo resultado en lugar de cobrar otra vez.
        var result = await gateway.ChargeAsync(message.OrderId.ToString(), message.CustomerId, message.Total, ct);
        var now = clock.GetUtcNow();

        if (result.Approved)
        {
            db.Payments.Add(Payment.Captured(message.OrderId, message.CustomerId, message.Total, result.Reference!, now));
            outbox.Enqueue(new PaymentCaptured(Guid.CreateVersion7(), now, message.OrderId, result.Reference!, message.Total));
            LogCaptured(logger, message.OrderId, message.Total);
        }
        else
        {
            db.Payments.Add(Payment.Declined(message.OrderId, message.CustomerId, message.Total, result.DeclineReason!, now));
            outbox.Enqueue(new PaymentDeclined(Guid.CreateVersion7(), now, message.OrderId, result.DeclineReason!));
            LogDeclined(logger, message.OrderId, result.DeclineReason!);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Cobro aplicado al pedido {OrderId} por {Amount}")]
    private static partial void LogCaptured(ILogger logger, Guid orderId, decimal amount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cobro rechazado para el pedido {OrderId}: {Reason}")]
    private static partial void LogDeclined(ILogger logger, Guid orderId, string reason);
}
