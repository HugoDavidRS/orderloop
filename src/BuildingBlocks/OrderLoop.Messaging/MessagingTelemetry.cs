using System.Diagnostics;
using System.Diagnostics.Metrics;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OrderLoop.Messaging.Outbox;

namespace OrderLoop.Messaging;

/// <summary>
/// Trazas y métricas de la mensajería, con los nombres de las convenciones semánticas de
/// OpenTelemetry para mensajería. El contexto de traza viaja en los encabezados AMQP
/// (<c>traceparent</c>/<c>tracestate</c>), así que un pedido produce una sola traza que cruza
/// los tres servicios.
/// </summary>
public static class MessagingTelemetry
{
    public const string SourceName = "OrderLoop.Messaging";

    internal static readonly ActivitySource Source = new(SourceName, "1.0.0");
    internal static readonly Meter Meter = new(SourceName, "1.0.0");

    internal static readonly Counter<long> Published = Meter.CreateCounter<long>(
        "orderloop.messaging.published", "{message}", "Mensajes publicados desde el outbox.");

    internal static readonly Counter<long> Consumed = Meter.CreateCounter<long>(
        "orderloop.messaging.consumed", "{message}", "Mensajes recibidos por resultado: processed, duplicate, retried, dead_lettered.");

    internal static readonly Histogram<double> OutboxDelay = Meter.CreateHistogram<double>(
        "orderloop.outbox.delay", "ms", "Tiempo entre que el evento ocurre y llega al broker.");

    internal static readonly Histogram<double> ProcessDuration = Meter.CreateHistogram<double>(
        "orderloop.messaging.process.duration", "ms", "Duración del manejo de un mensaje, incluida la transacción.");

    private static TextMapPropagator Propagator => Propagators.DefaultTextMapPropagator;

    internal static void Inject(ActivityContext context, IDictionary<string, string> headers) =>
        Propagator.Inject(new PropagationContext(context, Baggage.Current), headers, static (h, key, value) => h[key] = value);

    internal static ActivityContext Extract(IReadOnlyDictionary<string, string> headers) =>
        Propagator.Extract(default, headers, static (h, key) => h.TryGetValue(key, out var value) ? [value] : []).ActivityContext;

    internal static ActivityContext Extract(IDictionary<string, object?>? headers) =>
        Propagator.Extract(default, headers, static (h, key) =>
            RabbitMq.MessageHeaders.GetString(h, key) is { } value ? [value] : []).ActivityContext;

    internal static Activity? StartPublish(OutboxMessage message, string exchange)
    {
        var activity = Source.StartActivity($"publish {message.Type}", ActivityKind.Producer, Extract(message.Headers));
        return Tag(activity, "publish", exchange, message.Type, message.Id.ToString());
    }

    internal static Activity? StartProcess(string eventName, string? messageId, string queue, IDictionary<string, object?>? headers, int attempt)
    {
        var activity = Source.StartActivity($"process {eventName}", ActivityKind.Consumer, Extract(headers));
        activity?.SetTag("messaging.consumer.group.name", queue);
        activity?.SetTag("orderloop.attempt", attempt);
        return Tag(activity, "process", queue, eventName, messageId);
    }

    private static Activity? Tag(Activity? activity, string operation, string destination, string type, string? messageId)
    {
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.operation.type", operation);
        activity?.SetTag("messaging.destination.name", destination);
        activity?.SetTag("messaging.rabbitmq.destination.routing_key", type);
        activity?.SetTag("messaging.message.id", messageId);
        return activity;
    }
}

/// <summary>Guarda la traza activa en el mensaje del outbox, para continuarla al publicar.</summary>
internal sealed class TraceContextEnricher : IOutboxHeaderEnricher
{
    public void Enrich(IDictionary<string, string> headers)
    {
        if (Activity.Current is { } current)
        {
            MessagingTelemetry.Inject(current.Context, headers);
        }
    }
}
