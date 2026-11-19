using System.Text;
using System.Text.Json;
using OrderLoop.Contracts;

namespace OrderLoop.UnitTests.Messaging;

public sealed class EventRegistryTests
{
    [Fact]
    public void Todos_los_eventos_tienen_nombre_unico()
    {
        Assert.Equal(
            ["inventory.rejected", "inventory.reserved", "orders.placed", "payments.captured", "payments.declined"],
            EventRegistry.Names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Nombre_y_tipo_son_reversibles()
    {
        Assert.Equal("orders.placed", EventRegistry.NameOf<OrderPlaced>());
        Assert.True(EventRegistry.TryGetType("payments.declined", out var type));
        Assert.Equal(typeof(PaymentDeclined), type);
        Assert.False(EventRegistry.TryGetType("orders.shipped", out _));
    }

    [Fact]
    public void Ida_y_vuelta_en_json_conserva_el_evento()
    {
        var original = new OrderPlaced(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), "c-1", 10.5m, [new("TEC-001", 2)]);

        var json = EventRegistry.Serialize(original);
        var copy = (OrderPlaced)EventRegistry.Deserialize(typeof(OrderPlaced), Encoding.UTF8.GetBytes(json));

        Assert.Contains("\"orderId\"", json, StringComparison.Ordinal);
        Assert.Equal(original.OrderId, copy.OrderId);
        Assert.Equal(original.Lines, copy.Lines);
    }

    [Fact]
    public void Json_null_es_error() =>
        Assert.Throws<JsonException>(() => EventRegistry.Deserialize(typeof(StockRejected), "null"u8));

    [Fact]
    public void Tipo_sin_atributo_es_error() =>
        Assert.Throws<InvalidOperationException>(() => EventRegistry.NameOf(typeof(string)));
}
