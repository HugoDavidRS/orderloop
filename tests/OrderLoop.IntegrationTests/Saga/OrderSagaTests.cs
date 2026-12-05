using OrderLoop.Contracts;

namespace OrderLoop.IntegrationTests.Saga;

/// <summary>El flujo completo pedido → inventario → pago → pedido, con sus compensaciones.</summary>
public sealed class OrderSagaTests(Infrastructure infra) : IAsyncLifetime
{
    private SystemUnderTest _sut = null!;

    public async ValueTask InitializeAsync() => _sut = await SystemUnderTest.StartAsync(infra);

    public async ValueTask DisposeAsync() => await _sut.DisposeAsync();

    [Fact]
    public async Task Pedido_con_existencias_y_pago_aprobado_se_confirma()
    {
        var order = await _sut.PlaceAsync("cliente-feliz", ("TEC-001", 2), ("MOU-002", 1));

        var final = await _sut.WaitUntilFinalAsync(order.Id);

        Assert.Equal("Confirmed", final.Status);
        Assert.StartsWith("ch_", final.PaymentId, StringComparison.Ordinal);

        var payment = await _sut.PaymentAsync(order.Id);
        Assert.Equal("Captured", payment!.Status);
        Assert.Equal(order.Total, payment.Amount);

        // La reserva pasa a definitiva en cuanto inventario procesa PaymentCaptured.
        var reservation = await Eventually.HappensAsync(() => _sut.ReservationAsync(order.Id), r => r?.Status == "Committed");
        Assert.Equal("Committed", reservation!.Status);
        var teclado = await _sut.StockAsync("TEC-001");
        Assert.Equal((48, 0), (teclado.Available, teclado.Reserved));
    }

    [Fact]
    public async Task Sin_existencias_se_rechaza_sin_cobrar_ni_apartar()
    {
        var order = await _sut.PlaceAsync("cliente-1", ("CAM-005", 1), ("LAP-006", 5));

        var final = await _sut.WaitUntilFinalAsync(order.Id);

        Assert.Equal("Rejected", final.Status);
        Assert.Contains("LAP-006 (pedido 5, disponible 3)", final.RejectionReason, StringComparison.Ordinal);
        Assert.Null(await _sut.PaymentAsync(order.Id));
        Assert.Null(await _sut.ReservationAsync(order.Id));
        Assert.Equal(40, (await _sut.StockAsync("CAM-005")).Available);
    }

    [Fact]
    public async Task Pago_rechazado_libera_lo_apartado()
    {
        var order = await _sut.PlaceAsync("bloqueado-77", ("MON-003", 4));

        var final = await _sut.WaitUntilFinalAsync(order.Id);

        Assert.Equal("Rejected", final.Status);
        Assert.Equal("Tarjeta bloqueada por el banco emisor", final.RejectionReason);
        var reservation = await Eventually.HappensAsync(() => _sut.ReservationAsync(order.Id), r => r?.Status == "Released");
        Assert.Equal("Released", reservation!.Status);
        var monitor = await _sut.StockAsync("MON-003");
        Assert.Equal((10, 0), (monitor.Available, monitor.Reserved));
    }

    [Fact]
    public async Task Monto_sobre_el_limite_se_rechaza_por_fondos()
    {
        var order = await _sut.PlaceAsync("cliente-2", ("LAP-006", 2));

        var final = await _sut.WaitUntilFinalAsync(order.Id);

        Assert.Equal("Rejected", final.Status);
        Assert.StartsWith("Fondos insuficientes", final.RejectionReason, StringComparison.Ordinal);
        await Eventually.HappensAsync(() => _sut.StockAsync("LAP-006"), s => s.Available == 3);
        Assert.Equal(3, (await _sut.StockAsync("LAP-006")).Available);
    }

    [Fact]
    public async Task Pedidos_simultaneos_no_venden_mas_de_lo_que_hay()
    {
        // Quedan 3 laptops y llegan 8 pedidos de una al mismo tiempo.
        var orders = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => _sut.PlaceAsync($"cliente-{i:00}", ("LAP-006", 1))));

        var finals = await Task.WhenAll(orders.Select(o => _sut.WaitUntilFinalAsync(o.Id)));

        Assert.Equal(3, finals.Count(o => o.Status == "Confirmed"));
        Assert.Equal(5, finals.Count(o => o.Status == "Rejected"));
        Assert.All(finals.Where(o => o.Status == "Rejected"), o => Assert.Contains("LAP-006", o.RejectionReason, StringComparison.Ordinal));
        var stock = await Eventually.HappensAsync(() => _sut.StockAsync("LAP-006"), s => s.Reserved == 0);
        Assert.Equal((0, 0), (stock.Available, stock.Reserved));
    }

    [Fact]
    public async Task OrderPlaced_repetido_no_aparta_dos_veces()
    {
        var order = await _sut.PlaceAsync("cliente-3", ("AUD-004", 5));
        await _sut.WaitUntilFinalAsync(order.Id);

        // Misma orden reenviada como mensaje nuevo (otro MessageId): la reserva existente lo frena.
        await _sut.Bus.PublishAsync(new OrderPlaced(Guid.NewGuid(), DateTimeOffset.UtcNow, order.Id, "cliente-3", order.Total, [new("AUD-004", 5)]));
        await Task.Delay(1000, TestContext.Current.CancellationToken);

        var stock = await _sut.StockAsync("AUD-004");
        Assert.Equal((20, 0), (stock.Available, stock.Reserved));
    }
}
