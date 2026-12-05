using OrderLoop.Orders.Features;

namespace OrderLoop.UnitTests.Orders;

public sealed class PlaceOrderValidatorTests
{
    private static PlaceOrderRequest Valid() => new("cliente-1", [new("TEC-001", 1)]);

    [Fact]
    public void Peticion_valida_no_tiene_errores() =>
        Assert.Empty(PlaceOrderValidator.Validate(Valid(), "llave-1"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("con espacio")]
    public void Cliente_invalido(string? customerId)
    {
        var errors = PlaceOrderValidator.Validate(Valid() with { CustomerId = customerId }, null);
        Assert.Contains("customerId", errors.Keys);
    }

    [Fact]
    public void Sin_lineas()
    {
        Assert.Contains("lines", PlaceOrderValidator.Validate(Valid() with { Lines = [] }, null).Keys);
        Assert.Contains("lines", PlaceOrderValidator.Validate(Valid() with { Lines = null }, null).Keys);
    }

    [Fact]
    public void Demasiadas_lineas()
    {
        var lines = Enumerable.Range(0, 21).Select(_ => new PlaceOrderLine("TEC-001", 1)).ToList();
        Assert.Contains("lines", PlaceOrderValidator.Validate(Valid() with { Lines = lines }, null).Keys);
    }

    [Theory]
    [InlineData("tec-001", 1, "lines[0].sku")]
    [InlineData(null, 1, "lines[0].sku")]
    [InlineData("TEC-001", 0, "lines[0].quantity")]
    [InlineData("TEC-001", 101, "lines[0].quantity")]
    public void Linea_invalida(string? sku, int quantity, string key)
    {
        var errors = PlaceOrderValidator.Validate(Valid() with { Lines = [new(sku, quantity)] }, null);
        Assert.Contains(key, errors.Keys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void Llave_de_idempotencia_invalida(string key) =>
        Assert.Contains("Idempotency-Key", PlaceOrderValidator.Validate(Valid(), key).Keys);
}
