using Microsoft.Extensions.Options;
using OrderLoop.Payments.Domain;

namespace OrderLoop.UnitTests.Payments;

public sealed class FakePaymentGatewayTests
{
    private static readonly FakePaymentGateway Gateway = new(
        Options.Create(new FakeGatewayOptions { ApprovalLimit = 1000m, Latency = TimeSpan.Zero }),
        TimeProvider.System);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Aprueba_con_referencia_estable_por_llave()
    {
        var key = Guid.NewGuid().ToString();
        var first = await Gateway.ChargeAsync(key, "cliente-1", 999m, Ct);
        var second = await Gateway.ChargeAsync(key, "cliente-1", 999m, Ct);

        Assert.True(first.Approved);
        Assert.StartsWith("ch_", first.Reference, StringComparison.Ordinal);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Rechaza_sobre_el_limite()
    {
        var result = await Gateway.ChargeAsync(Guid.NewGuid().ToString(), "cliente-1", 1000.01m, Ct);
        Assert.False(result.Approved);
        Assert.Equal("Fondos insuficientes para 1000.01 MXN", result.DeclineReason);
    }

    [Fact]
    public async Task Rechaza_tarjeta_bloqueada_sin_importar_mayusculas()
    {
        var result = await Gateway.ChargeAsync(Guid.NewGuid().ToString(), "Bloqueado-9", 1m, Ct);
        Assert.False(result.Approved);
        Assert.Contains("bloqueada", result.DeclineReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Respeta_la_latencia_configurada()
    {
        var slow = new FakePaymentGateway(Options.Create(new FakeGatewayOptions { Latency = TimeSpan.FromMilliseconds(60) }), TimeProvider.System);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await slow.ChargeAsync(Guid.NewGuid().ToString(), "c-1", 1m, Ct);
        Assert.True(watch.ElapsedMilliseconds >= 50);
    }
}
