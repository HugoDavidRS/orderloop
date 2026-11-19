namespace OrderLoop.Contracts;

// Contratos públicos: agregar campos opcionales está bien; renombrar o quitar campos rompe a
// los consumidores que ya están desplegados.

/// <summary>Pedidos registró un pedido nuevo. Lo consume Inventario.</summary>
[EventName("orders.placed")]
public sealed record OrderPlaced(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    string CustomerId,
    decimal Total,
    IReadOnlyList<OrderPlacedLine> Lines) : IIntegrationEvent;

public sealed record OrderPlacedLine(string Sku, int Quantity);

/// <summary>Inventario apartó todas las líneas. Lo consumen Pedidos y Pagos.</summary>
[EventName("inventory.reserved")]
public sealed record StockReserved(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    string CustomerId,
    decimal Total) : IIntegrationEvent;

/// <summary>Faltó existencia de al menos un SKU; no se apartó nada. Lo consume Pedidos.</summary>
[EventName("inventory.rejected")]
public sealed record StockRejected(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    string Reason) : IIntegrationEvent;

/// <summary>El cobro se aplicó. Lo consumen Pedidos e Inventario.</summary>
[EventName("payments.captured")]
public sealed record PaymentCaptured(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    string PaymentId,
    decimal Amount) : IIntegrationEvent;

/// <summary>El cobro fue rechazado. Pedidos rechaza el pedido e Inventario libera la reserva.</summary>
[EventName("payments.declined")]
public sealed record PaymentDeclined(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid OrderId,
    string Reason) : IIntegrationEvent;
