using System.Diagnostics.Metrics;
using OrderLoop.Orders.Domain;

namespace OrderLoop.Orders;

/// <summary>Métricas de negocio del servicio de pedidos.</summary>
internal static class OrdersTelemetry
{
    public const string MeterName = "OrderLoop.Orders";

    private static readonly Meter Meter = new(MeterName, "1.0.0");

    private static readonly Counter<long> Placed = Meter.CreateCounter<long>(
        "orderloop.orders.placed", "{order}", "Pedidos registrados.");

    private static readonly Counter<long> Completed = Meter.CreateCounter<long>(
        "orderloop.orders.completed", "{order}", "Pedidos que llegaron a un estado final, por estado.");

    private static readonly Histogram<double> TimeToFinal = Meter.CreateHistogram<double>(
        "orderloop.orders.time_to_final", "ms", "Tiempo desde que se registra el pedido hasta que se confirma o rechaza.");

    public static void OrderPlaced() => Placed.Add(1);

    public static void OrderFinished(Order order)
    {
        var status = new KeyValuePair<string, object?>("orderloop.order.status", order.Status.ToString());
        Completed.Add(1, status);
        TimeToFinal.Record((order.UpdatedAt - order.CreatedAt).TotalMilliseconds, status);
    }
}
