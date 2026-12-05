using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderLoop.Contracts;
using OrderLoop.Messaging.Inbox;
using OrderLoop.Messaging.Outbox;
using OrderLoop.Messaging.RabbitMq;
using OrderLoop.Orders;
using OrderLoop.Orders.Features;
using OrderLoop.Orders.Persistence;

namespace OrderLoop.IntegrationTests.Orders;

/// <summary>El servicio de pedidos contra RabbitMQ real, sin inventario ni pagos.</summary>
public sealed class OrdersMessagingTests(Infrastructure infra) : IAsyncLifetime
{
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private ServiceFactory<OrdersApi> _factory = null!;
    private HttpClient _client = null!;
    private TestBus _bus = null!;

    private string OrdersQueue => $"orders.{_suffix}";

    public async ValueTask InitializeAsync()
    {
        var settings = infra.MessagingSettings(_suffix);
        settings["ConnectionStrings:Orders"] = await infra.CreateDatabaseAsync("orders");
        settings["Database:MigrateOnStartup"] = "true";
        _bus = await TestBus.ConnectAsync(infra.RabbitConnectionString, settings["Messaging:Exchange"]!);
        _factory = new ServiceFactory<OrdersApi>(settings);
        _client = _factory.CreateClient();
        await _bus.WaitForQueueAsync(OrdersQueue);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _bus.DisposeAsync();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<OrderResponse> PlaceAsync()
    {
        var response = await _client.PostAsJsonAsync("/orders", new PlaceOrderRequest("cliente-m", [new("CAM-005", 2)]), Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderResponse>(Ct))!;
    }

    private Task<OrderResponse> WaitForStatusAsync(Guid id, string status) =>
        Eventually.HappensAsync(
            async () => (await _client.GetFromJsonAsync<OrderResponse>($"/orders/{id}", Ct))!,
            o => o.Status == status);

    private async Task<T> InDbAsync<T>(Func<OrdersDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<OrdersDbContext>());
    }

    [Fact]
    public async Task Crear_pedido_publica_OrderPlaced_desde_el_outbox()
    {
        var spy = await _bus.SpyAsync("orders.placed");

        var order = await PlaceAsync();

        var delivery = await _bus.GetAsync(spy);
        Assert.NotNull(delivery);
        Assert.Equal("orders.placed", delivery.BasicProperties.Type);
        var placed = (OrderPlaced)EventRegistry.Deserialize(typeof(OrderPlaced), delivery.Body.Span);
        Assert.Equal(order.Id, placed.OrderId);
        Assert.Equal(order.Total, placed.Total);
        Assert.Equal(new OrderPlacedLine("CAM-005", 2), Assert.Single(placed.Lines));
        Assert.Equal(placed.EventId.ToString(), delivery.BasicProperties.MessageId);

        var pending = await Eventually.HappensAsync(
            () => InDbAsync(db => db.Set<OutboxMessage>().CountAsync(m => m.PublishedAt == null, Ct)),
            n => n == 0);
        Assert.Equal(0, pending);
    }

    [Fact]
    public async Task Sin_cola_destino_el_evento_espera_en_el_outbox()
    {
        // Nadie escucha orders.placed en este exchange: RabbitMQ devuelve el mensaje y el
        // despachador lo deja pendiente en lugar de perderlo.
        var order = await PlaceAsync();

        var row = await Eventually.HappensAsync(
            () => InDbAsync(db => db.Set<OutboxMessage>().AsNoTracking().SingleAsync(Ct)),
            m => m.Attempts >= 2);
        Assert.Null(row.PublishedAt);
        Assert.NotNull(row.LastError);

        // En cuanto aparece un consumidor, se publica.
        var spy = await _bus.SpyAsync("orders.placed");
        var delivery = await _bus.GetAsync(spy);
        Assert.NotNull(delivery);
        Assert.Contains(order.Id.ToString(), Encoding.UTF8.GetString(delivery.Body.Span), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Eventos_de_inventario_y_pago_confirman_el_pedido()
    {
        var order = await PlaceAsync();
        var now = DateTimeOffset.UtcNow;

        await _bus.PublishAsync(new StockReserved(Guid.NewGuid(), now, order.Id, order.CustomerId, order.Total));
        await WaitForStatusAsync(order.Id, "StockReserved");
        await _bus.PublishAsync(new PaymentCaptured(Guid.NewGuid(), now, order.Id, "pay-123", order.Total));

        var confirmed = await WaitForStatusAsync(order.Id, "Confirmed");
        Assert.Equal("Confirmed", confirmed.Status);
        Assert.Equal("pay-123", confirmed.PaymentId);
    }

    [Fact]
    public async Task Sin_existencias_rechaza_con_motivo()
    {
        var order = await PlaceAsync();

        await _bus.PublishAsync(new StockRejected(Guid.NewGuid(), DateTimeOffset.UtcNow, order.Id, "Sin existencias de CAM-005"));

        var rejected = await WaitForStatusAsync(order.Id, "Rejected");
        Assert.Equal("Sin existencias de CAM-005", rejected.RejectionReason);
    }

    [Fact]
    public async Task Entrega_duplicada_se_procesa_una_sola_vez()
    {
        var order = await PlaceAsync();
        var message = new PaymentDeclined(Guid.NewGuid(), DateTimeOffset.UtcNow, order.Id, "Fondos insuficientes");

        await _bus.PublishAsync(message);
        await _bus.PublishAsync(message);
        await WaitForStatusAsync(order.Id, "Rejected");

        var inboxRows = await Eventually.HappensAsync(
            async () =>
            {
                await Task.Delay(300, Ct);
                return await InDbAsync(db => db.Set<InboxMessage>().CountAsync(m => m.MessageId == message.EventId, Ct));
            },
            n => n == 1);
        Assert.Equal(1, inboxRows);
        Assert.Equal(0u, await _bus.CountAsync($"{OrdersQueue}.dlq"));
    }

    [Fact]
    public async Task Json_invalido_va_directo_a_dead_letters()
    {
        await _bus.PublishRawAsync("inventory.reserved", "{ esto no es json", Guid.NewGuid());

        var count = await Eventually.HappensAsync(() => _bus.CountAsync($"{OrdersQueue}.dlq"), n => n == 1);
        Assert.Equal(1u, count);
    }

    [Fact]
    public async Task Fallo_persistente_se_reintenta_y_termina_en_dead_letters()
    {
        // Pedido inexistente: el manejador lanza excepción en cada intento.
        await _bus.PublishAsync(new StockReserved(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), "x", 1m));

        var dlq = $"{OrdersQueue}.dlq";
        await Eventually.HappensAsync(() => _bus.CountAsync(dlq), n => n == 1);
        var dead = await _bus.GetAsync(dlq);
        Assert.NotNull(dead);
        Assert.Equal(3, MessageHeaders.GetAttempt(dead.BasicProperties.Headers));
        Assert.Contains("no existe", MessageHeaders.GetString(dead.BasicProperties.Headers, MessageHeaders.LastError), StringComparison.Ordinal);
    }
}
