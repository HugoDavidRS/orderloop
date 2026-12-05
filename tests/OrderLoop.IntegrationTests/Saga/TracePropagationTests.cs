using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using OrderLoop.Messaging;
using OrderLoop.Orders.Features;

namespace OrderLoop.IntegrationTests.Saga;

/// <summary>Un pedido produce una sola traza que cruza los tres servicios por RabbitMQ.</summary>
public sealed class TracePropagationTests(Infrastructure infra) : IAsyncLifetime
{
    private readonly ConcurrentBag<Activity> _activities = [];
    private ActivityListener _listener = null!;
    private SystemUnderTest _sut = null!;

    public async ValueTask InitializeAsync()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingTelemetry.SourceName,
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _activities.Add,
        };
        ActivitySource.AddActivityListener(_listener);
        _sut = await SystemUnderTest.StartAsync(infra);
    }

    public async ValueTask DisposeAsync()
    {
        await _sut.DisposeAsync();
        _listener.Dispose();
    }

    [Fact]
    public async Task Todos_los_saltos_comparten_la_traza_de_la_peticion()
    {
        var traceId = ActivityTraceId.CreateRandom();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/orders")
        {
            Content = JsonContent.Create(new PlaceOrderRequest("cliente-traza", [new("MOU-002", 1)])),
        };
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");

        var response = await _sut.Orders.SendAsync(request, TestContext.Current.CancellationToken);
        var order = (await response.Content.ReadFromJsonAsync<OrderResponse>(TestContext.Current.CancellationToken))!;
        await _sut.WaitUntilFinalAsync(order.Id);

        string[] expected =
        [
            "publish orders.placed", "process orders.placed",
            "publish inventory.reserved", "process inventory.reserved",
            "publish payments.captured", "process payments.captured",
        ];
        var spans = await Eventually.HappensAsync(
            () => Task.FromResult(_activities.Where(a => a.TraceId == traceId).ToList()),
            list => expected.All(name => list.Any(a => a.DisplayName == name)));

        Assert.All(expected, name => Assert.Contains(spans, a => a.DisplayName == name));

        // inventory.reserved lo consumen dos servicios: pedidos y pagos.
        var consumers = spans.Where(a => a.DisplayName == "process inventory.reserved")
            .Select(a => a.GetTagItem("messaging.consumer.group.name") as string)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal([$"orders.{_sut.Suffix}", $"payments.{_sut.Suffix}"], consumers);

        // Cada proceso cuelga de una publicación.
        var publishIds = spans.Where(a => a.Kind == ActivityKind.Producer).Select(a => a.SpanId).ToHashSet();
        Assert.All(spans.Where(a => a.Kind == ActivityKind.Consumer), a => Assert.Contains(a.ParentSpanId, publishIds));
    }
}
