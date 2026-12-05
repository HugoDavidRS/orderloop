using Microsoft.EntityFrameworkCore;
using OrderLoop.Contracts;
using OrderLoop.Messaging;
using OrderLoop.Orders.Domain;
using OrderLoop.Orders.Persistence;

namespace OrderLoop.Orders.Features;

/// <summary>Base común: carga el pedido, aplica la transición y registra si se ignoró.</summary>
internal abstract partial class OrderEventHandler<TEvent>(OrdersDbContext db, TimeProvider clock, ILogger logger)
    : IIntegrationEventHandler<TEvent>
    where TEvent : IIntegrationEvent
{
    public async Task HandleAsync(TEvent message, CancellationToken ct)
    {
        var orderId = OrderIdOf(message);
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new InvalidOperationException($"El pedido {orderId} no existe.");

        if (!Apply(order, message, clock.GetUtcNow()))
        {
            LogIgnored(logger, typeof(TEvent).Name, orderId, order.Status);
            return;
        }

        if (order.IsFinal)
        {
            OrdersTelemetry.OrderFinished(order);
        }
    }

    protected abstract Guid OrderIdOf(TEvent message);

    protected abstract bool Apply(Order order, TEvent message, DateTimeOffset now);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Event} ignorado: el pedido {OrderId} ya está en {Status}")]
    private static partial void LogIgnored(ILogger logger, string @event, Guid orderId, OrderStatus status);
}

internal sealed class StockReservedHandler(OrdersDbContext db, TimeProvider clock, ILogger<StockReservedHandler> logger)
    : OrderEventHandler<StockReserved>(db, clock, logger)
{
    protected override Guid OrderIdOf(StockReserved message) => message.OrderId;

    protected override bool Apply(Order order, StockReserved message, DateTimeOffset now) => order.MarkStockReserved(now);
}

internal sealed class StockRejectedHandler(OrdersDbContext db, TimeProvider clock, ILogger<StockRejectedHandler> logger)
    : OrderEventHandler<StockRejected>(db, clock, logger)
{
    protected override Guid OrderIdOf(StockRejected message) => message.OrderId;

    protected override bool Apply(Order order, StockRejected message, DateTimeOffset now) => order.Reject(message.Reason, now);
}

internal sealed class PaymentCapturedHandler(OrdersDbContext db, TimeProvider clock, ILogger<PaymentCapturedHandler> logger)
    : OrderEventHandler<PaymentCaptured>(db, clock, logger)
{
    protected override Guid OrderIdOf(PaymentCaptured message) => message.OrderId;

    protected override bool Apply(Order order, PaymentCaptured message, DateTimeOffset now) => order.Confirm(message.PaymentId, now);
}

internal sealed class PaymentDeclinedHandler(OrdersDbContext db, TimeProvider clock, ILogger<PaymentDeclinedHandler> logger)
    : OrderEventHandler<PaymentDeclined>(db, clock, logger)
{
    protected override Guid OrderIdOf(PaymentDeclined message) => message.OrderId;

    protected override bool Apply(Order order, PaymentDeclined message, DateTimeOffset now) => order.Reject(message.Reason, now);
}
