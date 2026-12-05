using System.Net;
using System.Net.Http.Json;
using OrderLoop.Orders;
using OrderLoop.Orders.Features;

namespace OrderLoop.IntegrationTests.Orders;

public sealed class OrdersApiTests(Infrastructure infra) : IAsyncLifetime
{
    private ServiceFactory<OrdersApi> _factory = null!;
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        var connection = await infra.CreateDatabaseAsync("orders");
        var settings = infra.MessagingSettings(Guid.NewGuid().ToString("N"));
        settings["ConnectionStrings:Orders"] = connection;
        settings["Database:MigrateOnStartup"] = "true";
        _factory = new ServiceFactory<OrdersApi>(settings);
        _client = _factory.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PlaceOrderRequest Request(string customer = "cliente-1") =>
        new(customer, [new("TEC-001", 2), new("MOU-002", 1)]);

    [Fact]
    public async Task Crear_pedido_devuelve_202_con_precios_del_catalogo()
    {
        var response = await _client.PostAsJsonAsync("/orders", Request(), Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var order = await response.Content.ReadFromJsonAsync<OrderResponse>(Ct);
        Assert.NotNull(order);
        Assert.Equal("Pending", order.Status);
        Assert.Equal((2 * 1299m) + 549m, order.Total);
        Assert.Equal($"/orders/{order.Id}", response.Headers.Location?.ToString());

        var fetched = await _client.GetFromJsonAsync<OrderResponse>($"/orders/{order.Id}", Ct);
        Assert.Equal(order.Id, fetched!.Id);
        Assert.Equal(2, fetched.Lines.Count);
    }

    [Fact]
    public async Task Misma_llave_de_idempotencia_devuelve_el_pedido_original()
    {
        using var first = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = JsonContent.Create(Request()) };
        first.Headers.Add("Idempotency-Key", "compra-123");
        using var second = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = JsonContent.Create(Request()) };
        second.Headers.Add("Idempotency-Key", "compra-123");

        var r1 = await _client.SendAsync(first, Ct);
        var r2 = await _client.SendAsync(second, Ct);

        Assert.Equal(HttpStatusCode.Accepted, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var o1 = await r1.Content.ReadFromJsonAsync<OrderResponse>(Ct);
        var o2 = await r2.Content.ReadFromJsonAsync<OrderResponse>(Ct);
        Assert.Equal(o1!.Id, o2!.Id);

        var page = await _client.GetFromJsonAsync<PagedResponse<OrderResponse>>("/orders?customerId=cliente-1", Ct);
        Assert.Equal(1, page!.Total);
    }

    [Fact]
    public async Task Peticiones_simultaneas_con_la_misma_llave_crean_un_solo_pedido()
    {
        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = JsonContent.Create(Request("cliente-c")) };
            request.Headers.Add("Idempotency-Key", "carrera-1");
            var response = await _client.SendAsync(request, Ct);
            return (await response.Content.ReadFromJsonAsync<OrderResponse>(Ct))!.Id;
        });

        var ids = await Task.WhenAll(tasks);

        Assert.Single(ids.Distinct());
        var page = await _client.GetFromJsonAsync<PagedResponse<OrderResponse>>("/orders?customerId=cliente-c", Ct);
        Assert.Equal(1, page!.Total);
    }

    [Fact]
    public async Task Peticion_invalida_devuelve_400_con_detalle()
    {
        var response = await _client.PostAsJsonAsync("/orders", new PlaceOrderRequest("x", [new("tec", 0)]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("customerId", body, StringComparison.Ordinal);
        Assert.Contains("lines[0].quantity", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sku_inexistente_devuelve_422()
    {
        var response = await _client.PostAsJsonAsync("/orders", new PlaceOrderRequest("cliente-1", [new("ZZZ-999", 1)]), Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("ZZZ-999", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pedido_inexistente_devuelve_404()
    {
        var response = await _client.GetAsync($"/orders/{Guid.NewGuid()}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Listado_filtra_y_pagina()
    {
        for (var i = 0; i < 3; i++)
        {
            (await _client.PostAsJsonAsync("/orders", Request("cliente-p"), Ct)).EnsureSuccessStatusCode();
        }

        var page = await _client.GetFromJsonAsync<PagedResponse<OrderResponse>>("/orders?customerId=cliente-p&status=pending&pageSize=2", Ct);
        Assert.Equal(3, page!.Total);
        Assert.Equal(2, page.Items.Count);

        var bad = await _client.GetAsync("/orders?status=Enviado&pageSize=0", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Catalogo_y_salud()
    {
        var products = await _client.GetFromJsonAsync<List<ProductResponse>>("/products", Ct);
        Assert.Equal(6, products!.Count);

        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health/live", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/openapi/v1.json", Ct)).StatusCode);
    }
}
