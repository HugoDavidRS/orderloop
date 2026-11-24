using System.Net.Http.Json;
using OrderLoop.Inventory;
using OrderLoop.Inventory.Features;
using OrderLoop.Orders;
using OrderLoop.Orders.Features;
using OrderLoop.Payments;
using OrderLoop.Payments.Features;

namespace OrderLoop.IntegrationTests.Saga;

/// <summary>
/// Los tres servicios en el mismo proceso de prueba, cada uno con su base de datos, hablando por
/// un exchange de RabbitMQ propio de la prueba. Es el sistema completo salvo el contenedor.
/// </summary>
public sealed class SystemUnderTest : IAsyncDisposable
{
    private readonly ServiceFactory<OrdersApi> _orders;
    private readonly ServiceFactory<InventoryApi> _inventory;
    private readonly ServiceFactory<PaymentsApi> _payments;

    private SystemUnderTest(
        ServiceFactory<OrdersApi> orders,
        ServiceFactory<InventoryApi> inventory,
        ServiceFactory<PaymentsApi> payments,
        TestBus bus,
        string suffix)
    {
        _orders = orders;
        _inventory = inventory;
        _payments = payments;
        Bus = bus;
        Suffix = suffix;
        Orders = orders.CreateClient();
        Inventory = inventory.CreateClient();
        Payments = payments.CreateClient();
    }

    public HttpClient Orders { get; }

    public HttpClient Inventory { get; }

    public HttpClient Payments { get; }

    public TestBus Bus { get; }

    public string Suffix { get; }

    public static async Task<SystemUnderTest> StartAsync(Infrastructure infra)
    {
        var suffix = Guid.NewGuid().ToString("N");

        async Task<Dictionary<string, string?>> SettingsAsync(string connectionName, string db)
        {
            var settings = infra.MessagingSettings(suffix);
            settings[$"ConnectionStrings:{connectionName}"] = await infra.CreateDatabaseAsync(db);
            settings["Database:MigrateOnStartup"] = "true";
            settings["PaymentGateway:Latency"] = "00:00:00";
            return settings;
        }

        var orders = new ServiceFactory<OrdersApi>(await SettingsAsync("Orders", "orders"));
        var inventory = new ServiceFactory<InventoryApi>(await SettingsAsync("Inventory", "inventory"));
        var payments = new ServiceFactory<PaymentsApi>(await SettingsAsync("Payments", "payments"));
        var bus = await TestBus.ConnectAsync(infra.RabbitConnectionString, $"orderloop.events.{suffix}");

        var sut = new SystemUnderTest(orders, inventory, payments, bus, suffix);
        foreach (var queue in new[] { "orders", "inventory", "payments" })
        {
            await bus.WaitForQueueAsync($"{queue}.{suffix}");
        }

        return sut;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async Task<OrderResponse> PlaceAsync(string customer, params (string Sku, int Quantity)[] lines)
    {
        var request = new PlaceOrderRequest(customer, [.. lines.Select(l => new PlaceOrderLine(l.Sku, l.Quantity))]);
        var response = await Orders.PostAsJsonAsync("/orders", request, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderResponse>(Ct))!;
    }

    public Task<OrderResponse> WaitUntilFinalAsync(Guid orderId) =>
        Eventually.HappensAsync(
            async () => (await Orders.GetFromJsonAsync<OrderResponse>($"/orders/{orderId}", Ct))!,
            o => o.Status is "Confirmed" or "Rejected",
            TimeSpan.FromSeconds(30));

    public async Task<StockResponse> StockAsync(string sku) =>
        (await Inventory.GetFromJsonAsync<StockResponse>($"/stock/{sku}", Ct))!;

    public async Task<PaymentResponse?> PaymentAsync(Guid orderId)
    {
        var response = await Payments.GetAsync($"/payments/{orderId}", Ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<PaymentResponse>(Ct) : null;
    }

    public async Task<ReservationResponse?> ReservationAsync(Guid orderId)
    {
        var response = await Inventory.GetAsync($"/reservations/{orderId}", Ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ReservationResponse>(Ct) : null;
    }

    public async ValueTask DisposeAsync()
    {
        Orders.Dispose();
        Inventory.Dispose();
        Payments.Dispose();
        await _orders.DisposeAsync();
        await _inventory.DisposeAsync();
        await _payments.DisposeAsync();
        await Bus.DisposeAsync();
    }
}
