using Microsoft.Extensions.Options;

namespace OrderLoop.Payments.Domain;

public sealed record GatewayResult(bool Approved, string? Reference, string? DeclineReason)
{
    public static GatewayResult Approve(string reference) => new(true, reference, null);

    public static GatewayResult Decline(string reason) => new(false, null, reason);
}

/// <summary>
/// Pasarela de cobro. La llave de idempotencia se manda a la pasarela para que un
/// reintento del mismo pedido no cobre dos veces, como hacen las pasarelas reales.
/// </summary>
public interface IPaymentGateway
{
    Task<GatewayResult> ChargeAsync(string idempotencyKey, string customerId, decimal amount, CancellationToken ct);
}

public sealed class FakeGatewayOptions
{
    public const string SectionName = "PaymentGateway";

    /// <summary>Montos mayores se rechazan como "fondos insuficientes".</summary>
    public decimal ApprovalLimit { get; set; } = 30_000m;

    /// <summary>Clientes con este prefijo tienen la tarjeta bloqueada.</summary>
    public string BlockedCustomerPrefix { get; set; } = "bloqueado";

    /// <summary>Latencia simulada de la llamada a la pasarela.</summary>
    public TimeSpan Latency { get; set; } = TimeSpan.FromMilliseconds(80);
}

/// <summary>
/// Pasarela simulada y determinista: el mismo pedido siempre obtiene el mismo resultado y la
/// misma referencia, que es lo que una pasarela real garantiza con la llave de idempotencia.
/// </summary>
public sealed class FakePaymentGateway(IOptions<FakeGatewayOptions> options, TimeProvider clock) : IPaymentGateway
{
    public async Task<GatewayResult> ChargeAsync(string idempotencyKey, string customerId, decimal amount, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(customerId);

        var settings = options.Value;
        if (settings.Latency > TimeSpan.Zero)
        {
            await Task.Delay(settings.Latency, clock, ct);
        }

        if (customerId.StartsWith(settings.BlockedCustomerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return GatewayResult.Decline("Tarjeta bloqueada por el banco emisor");
        }

        if (amount > settings.ApprovalLimit)
        {
            return GatewayResult.Decline($"Fondos insuficientes para {amount:0.00} MXN");
        }

        return GatewayResult.Approve($"ch_{idempotencyKey.Replace("-", string.Empty, StringComparison.Ordinal)[..20]}");
    }
}
