using OrderLoop.Inventory.Domain;

namespace OrderLoop.UnitTests.Inventory;

public sealed class StockTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Reservar_mueve_de_disponible_a_apartado()
    {
        var item = new StockItem("TEC-001", 5);
        item.Reserve(3);
        Assert.Equal((2, 3), (item.Available, item.Reserved));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void No_se_reserva_cero_ni_mas_de_lo_disponible(int quantity)
    {
        var item = new StockItem("TEC-001", 5);
        Assert.False(item.CanReserve(quantity));
        Assert.Throws<InvalidOperationException>(() => item.Reserve(quantity));
    }

    [Fact]
    public void Liberar_y_confirmar()
    {
        var item = new StockItem("TEC-001", 10);
        item.Reserve(4);
        item.Release(1);
        Assert.Equal((7, 3), (item.Available, item.Reserved));
        item.Commit(3);
        Assert.Equal((7, 0), (item.Available, item.Reserved));
        Assert.Throws<ArgumentOutOfRangeException>(() => item.Commit(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => item.Release(1));
    }

    [Fact]
    public void Reabastecer_no_acepta_negativos()
    {
        var item = new StockItem("TEC-001", 1);
        item.Restock(20);
        Assert.Equal(20, item.Available);
        Assert.Throws<ArgumentOutOfRangeException>(() => item.Restock(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StockItem("X", -1));
    }

    private static (Reservation, Dictionary<string, StockItem>) Reserved()
    {
        var stock = new Dictionary<string, StockItem> { ["A"] = new("A", 10), ["B"] = new("B", 10) };
        stock["A"].Reserve(2);
        stock["B"].Reserve(1);
        return (Reservation.Create(Guid.NewGuid(), [new("A", 2), new("B", 1)], Now), stock);
    }

    [Fact]
    public void Liberar_reserva_devuelve_todas_las_lineas_una_vez()
    {
        var (reservation, stock) = Reserved();

        Assert.True(reservation.Release(stock, Now));
        Assert.False(reservation.Release(stock, Now));
        Assert.False(reservation.Commit(stock, Now));

        Assert.Equal(ReservationStatus.Released, reservation.Status);
        Assert.Equal((10, 0), (stock["A"].Available, stock["A"].Reserved));
        Assert.Equal((10, 0), (stock["B"].Available, stock["B"].Reserved));
    }

    [Fact]
    public void Confirmar_reserva_descuenta_definitivamente()
    {
        var (reservation, stock) = Reserved();

        Assert.True(reservation.Commit(stock, Now.AddMinutes(1)));

        Assert.Equal(ReservationStatus.Committed, reservation.Status);
        Assert.Equal(Now.AddMinutes(1), reservation.UpdatedAt);
        Assert.Equal((8, 0), (stock["A"].Available, stock["A"].Reserved));
    }
}
