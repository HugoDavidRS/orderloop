using OrderLoop.Orders.Domain;

namespace OrderLoop.UnitTests.Orders;

public sealed class OrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static Order NewOrder(params OrderLine[] lines) =>
        Order.Place(Guid.NewGuid(), "cliente-1", lines.Length > 0 ? lines : [new("TEC-001", 2, 100m)], null, Now);

    [Fact]
    public void Place_calcula_total_y_queda_pendiente()
    {
        var order = NewOrder(new("TEC-001", 2, 1299m), new("MOU-002", 1, 549m));

        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Equal(3147m, order.Total);
        Assert.Equal(2, order.Lines.Count);
        Assert.Equal(Now, order.CreatedAt);
    }

    [Fact]
    public void Place_fusiona_lineas_del_mismo_sku()
    {
        var order = NewOrder(new("TEC-001", 2, 10m), new("TEC-001", 3, 10m));

        var line = Assert.Single(order.Lines);
        Assert.Equal(5, line.Quantity);
        Assert.Equal(50m, order.Total);
    }

    [Fact]
    public void Place_sin_lineas_falla()
    {
        var ex = Assert.Throws<DomainException>(() => Order.Place(Guid.NewGuid(), "c-1", [], null, Now));
        Assert.Contains("al menos una línea", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Place_con_demasiados_productos_falla()
    {
        var lines = Enumerable.Range(0, Order.MaxLines + 1).Select(i => new OrderLine($"SKU-{i:000}", 1, 1m));
        Assert.Throws<DomainException>(() => Order.Place(Guid.NewGuid(), "c-1", lines, null, Now));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, -5)]
    public void Linea_con_cantidad_o_precio_invalido_falla(int quantity, decimal price) =>
        Assert.Throws<DomainException>(() => new OrderLine("TEC-001", quantity, price));

    [Fact]
    public void Flujo_feliz_pending_reservado_confirmado()
    {
        var order = NewOrder();
        var later = Now.AddSeconds(2);

        Assert.True(order.MarkStockReserved(later));
        Assert.Equal(OrderStatus.StockReserved, order.Status);
        Assert.True(order.Confirm("pay-1", later));
        Assert.Equal(OrderStatus.Confirmed, order.Status);
        Assert.Equal("pay-1", order.PaymentId);
        Assert.Equal(later, order.UpdatedAt);
        Assert.True(order.IsFinal);
    }

    [Fact]
    public void Reserva_duplicada_se_ignora()
    {
        var order = NewOrder();
        Assert.True(order.MarkStockReserved(Now));
        Assert.False(order.MarkStockReserved(Now));
    }

    [Fact]
    public void Cobro_que_llega_antes_que_la_reserva_confirma()
    {
        var order = NewOrder();
        Assert.True(order.Confirm("pay-1", Now));
        Assert.False(order.MarkStockReserved(Now));
        Assert.Equal(OrderStatus.Confirmed, order.Status);
    }

    [Fact]
    public void Rechazo_guarda_motivo_y_es_final()
    {
        var order = NewOrder();
        Assert.True(order.Reject("Sin existencias", Now));
        Assert.Equal(OrderStatus.Rejected, order.Status);
        Assert.Equal("Sin existencias", order.RejectionReason);
        Assert.False(order.Confirm("pay-1", Now));
        Assert.False(order.Reject("otro", Now));
    }

    [Fact]
    public void Pedido_confirmado_no_se_rechaza()
    {
        var order = NewOrder();
        order.Confirm("pay-1", Now);
        Assert.False(order.Reject("tarde", Now));
        Assert.Equal(OrderStatus.Confirmed, order.Status);
    }
}
