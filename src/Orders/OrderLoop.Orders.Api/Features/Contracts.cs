using OrderLoop.Orders.Domain;

namespace OrderLoop.Orders.Features;

public sealed record PlaceOrderRequest(string? CustomerId, IReadOnlyList<PlaceOrderLine>? Lines);

public sealed record PlaceOrderLine(string? Sku, int Quantity);

public sealed record OrderLineResponse(string Sku, int Quantity, decimal UnitPrice, decimal Subtotal);

public sealed record OrderResponse(
    Guid Id,
    string CustomerId,
    string Status,
    decimal Total,
    IReadOnlyList<OrderLineResponse> Lines,
    string? RejectionReason,
    string? PaymentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static OrderResponse From(Order order) => new(
        order.Id,
        order.CustomerId,
        order.Status.ToString(),
        order.Total,
        [.. order.Lines.Select(l => new OrderLineResponse(l.Sku, l.Quantity, l.UnitPrice, l.Subtotal))],
        order.RejectionReason,
        order.PaymentId,
        order.CreatedAt,
        order.UpdatedAt);
}

public sealed record ProductResponse(string Sku, string Name, decimal Price);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
