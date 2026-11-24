namespace OrderLoop.Payments.Domain;

public enum PaymentStatus
{
    Captured,
    Declined,
}

/// <summary>Resultado del cobro de un pedido. Uno por pedido (índice único en OrderId).</summary>
public sealed class Payment
{
    private Payment()
    {
        CustomerId = null!;
    }

    public Guid Id { get; private set; }

    public Guid OrderId { get; private set; }

    public string CustomerId { get; private set; }

    public decimal Amount { get; private set; }

    public PaymentStatus Status { get; private set; }

    public string? ProviderReference { get; private set; }

    public string? DeclineReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Payment Captured(Guid orderId, string customerId, decimal amount, string reference, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OrderId = orderId,
            CustomerId = customerId,
            Amount = amount,
            Status = PaymentStatus.Captured,
            ProviderReference = reference,
            CreatedAt = now,
        };

    public static Payment Declined(Guid orderId, string customerId, decimal amount, string reason, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OrderId = orderId,
            CustomerId = customerId,
            Amount = amount,
            Status = PaymentStatus.Declined,
            DeclineReason = reason,
            CreatedAt = now,
        };
}
