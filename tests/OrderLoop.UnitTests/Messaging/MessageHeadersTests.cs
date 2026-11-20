using System.Text;
using OrderLoop.Messaging.RabbitMq;

namespace OrderLoop.UnitTests.Messaging;

public sealed class MessageHeadersTests
{
    [Fact]
    public void Sin_encabezado_es_el_primer_intento()
    {
        Assert.Equal(1, MessageHeaders.GetAttempt(null));
        Assert.Equal(1, MessageHeaders.GetAttempt(new Dictionary<string, object?>()));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(3L)]
    public void Intento_numerico(object value) =>
        Assert.Equal(3, MessageHeaders.GetAttempt(new Dictionary<string, object?> { [MessageHeaders.Attempt] = value }));

    [Fact]
    public void Intento_como_texto() =>
        Assert.Equal(4, MessageHeaders.GetAttempt(new Dictionary<string, object?> { [MessageHeaders.Attempt] = "4"u8.ToArray() }));

    [Fact]
    public void Texto_llega_como_bytes()
    {
        var headers = new Dictionary<string, object?> { ["traceparent"] = Encoding.UTF8.GetBytes("00-abc-01"), ["n"] = 5, ["vacio"] = null };

        Assert.Equal("00-abc-01", MessageHeaders.GetString(headers, "traceparent"));
        Assert.Equal("5", MessageHeaders.GetString(headers, "n"));
        Assert.Null(MessageHeaders.GetString(headers, "vacio"));
        Assert.Null(MessageHeaders.GetString(headers, "no-existe"));
    }

    [Theory]
    [InlineData(1, 200)]
    [InlineData(2, 400)]
    [InlineData(3, 800)]
    [InlineData(10, 30_000)]
    public void Espera_exponencial_con_tope(int attempt, int expectedMs) =>
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), MessageHeaders.RetryDelay(TimeSpan.FromMilliseconds(200), attempt));
}
