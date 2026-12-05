using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using OrderLoop.Contracts;
using OrderLoop.Messaging.Inbox;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace OrderLoop.Messaging.RabbitMq;

/// <summary>
/// Consume la cola del servicio. Para cada manejador del evento abre una transacción, revisa el
/// inbox, ejecuta el manejador y guarda el registro del inbox junto con sus cambios. Si algo
/// falla, vuelve a encolar el mensaje con espera exponencial; tras <c>MaxAttempts</c> lo manda a
/// la cola de dead letters. Un JSON inválido o un tipo desconocido va directo a dead letters.
/// </summary>
internal sealed partial class RabbitMqConsumer<TDbContext>(
    RabbitMqConnection connection,
    IServiceScopeFactory scopes,
    IEnumerable<HandlerRegistration> registrations,
    IOptions<MessagingOptions> options,
    TimeProvider clock,
    ILogger<RabbitMqConsumer<TDbContext>> logger) : BackgroundService
    where TDbContext : DbContext
{
    private const int ImmediateConflictRetries = 5;

    private readonly ILookup<string, HandlerRegistration> _handlers = registrations.ToLookup(r => r.EventName, StringComparer.Ordinal);
    private IChannel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var conn = await connection.GetAsync(stoppingToken);
        _channel = await conn.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true,
                consumerDispatchConcurrency: settings.ConsumerConcurrency),
            stoppingToken);

        await Topology.DeclareQueueAsync(_channel, settings, _handlers.Select(g => g.Key), stoppingToken);
        await _channel.BasicQosAsync(0, settings.PrefetchCount, global: false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, delivery) => OnReceivedAsync(delivery, stoppingToken);
        await _channel.BasicConsumeAsync(settings.QueueName, autoAck: false, consumer, stoppingToken);
        LogListening(logger, settings.QueueName, string.Join(", ", _handlers.Select(g => g.Key)));

        await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private async Task OnReceivedAsync(BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        var channel = _channel!;
        var eventName = delivery.BasicProperties.Type ?? delivery.RoutingKey;

        if (!Guid.TryParse(delivery.BasicProperties.MessageId, out var messageId) ||
            !EventRegistry.TryGetType(eventName, out var eventType))
        {
            LogPoison(logger, eventName, delivery.BasicProperties.MessageId, "MessageId o tipo desconocido");
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, ct);
            return;
        }

        var attempt = MessageHeaders.GetAttempt(delivery.BasicProperties.Headers);
        using var activity = MessagingTelemetry.StartProcess(
            eventName, delivery.BasicProperties.MessageId, options.Value.QueueName, delivery.BasicProperties.Headers, attempt);
        var started = Stopwatch.GetTimestamp();

        IIntegrationEvent message;
        try
        {
            message = EventRegistry.Deserialize(eventType, delivery.Body.Span);
        }
        catch (JsonException ex)
        {
            LogPoison(logger, eventName, delivery.BasicProperties.MessageId, ex.Message);
            activity?.SetStatus(ActivityStatusCode.Error, "JSON inválido");
            Count(eventName, "dead_lettered");
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, ct);
            return;
        }

        try
        {
            var processed = false;
            foreach (var registration in _handlers[eventName])
            {
                processed |= await HandleWithConflictRetryAsync(registration, messageId, message, ct);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
            Count(eventName, processed ? "processed" : "duplicate");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.AddException(ex);
            var outcome = await RetryOrDeadLetterAsync(channel, delivery, ex, ct);
            Count(eventName, outcome);
        }
        finally
        {
            MessagingTelemetry.ProcessDuration.Record(
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("messaging.rabbitmq.destination.routing_key", eventName));
        }
    }

    private static void Count(string eventName, string outcome) =>
        MessagingTelemetry.Consumed.Add(
            1,
            new KeyValuePair<string, object?>("messaging.rabbitmq.destination.routing_key", eventName),
            new KeyValuePair<string, object?>("orderloop.outcome", outcome));

    /// <summary>
    /// Un conflicto de concurrencia optimista (dos mensajes tocando la misma fila) se resuelve
    /// repitiendo de inmediato con datos frescos; no hace falta pasar por la cola de reintentos.
    /// </summary>
    private async Task<bool> HandleWithConflictRetryAsync(HandlerRegistration registration, Guid messageId, IIntegrationEvent message, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await HandleOnceAsync(registration, messageId, message, ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < ImmediateConflictRetries)
            {
                Activity.Current?.AddEvent(new ActivityEvent("concurrency_conflict", tags: new ActivityTagsCollection { ["orderloop.retry"] = attempt }));
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25)), clock, ct);
            }
        }
    }

    /// <summary>Devuelve false si el manejador ya había procesado este mensaje.</summary>
    private async Task<bool> HandleOnceAsync(HandlerRegistration registration, Guid messageId, IIntegrationEvent message, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var alreadyProcessed = await db.Set<InboxMessage>()
            .AnyAsync(m => m.MessageId == messageId && m.Handler == registration.HandlerName, ct);
        if (alreadyProcessed)
        {
            LogDuplicate(logger, registration.EventName, messageId, registration.HandlerName);
            return false;
        }

        await registration.InvokeAsync(scope.ServiceProvider, message, ct);
        db.Set<InboxMessage>().Add(new InboxMessage
        {
            MessageId = messageId,
            Handler = registration.HandlerName,
            ProcessedAt = clock.GetUtcNow(),
        });

        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: ModelBuilderExtensions.InboxTable })
        {
            // Otra entrega del mismo mensaje terminó primero: sus cambios ya están guardados.
            LogDuplicate(logger, registration.EventName, messageId, registration.HandlerName);
            return false;
        }
    }

    private async Task<string> RetryOrDeadLetterAsync(IChannel channel, BasicDeliverEventArgs delivery, Exception error, CancellationToken ct)
    {
        var settings = options.Value;
        var attempt = MessageHeaders.GetAttempt(delivery.BasicProperties.Headers);
        var eventName = delivery.BasicProperties.Type ?? delivery.RoutingKey;

        if (attempt >= settings.MaxAttempts)
        {
            LogDeadLettered(logger, error, eventName, delivery.BasicProperties.MessageId, attempt);
            await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, ct);
            return "dead_lettered";
        }

        var delay = MessageHeaders.RetryDelay(settings.RetryBaseDelay, attempt);
        LogRetry(logger, error, eventName, delivery.BasicProperties.MessageId, attempt, delay.TotalMilliseconds);
        await Task.Delay(delay, clock, ct);

        // Se publica una copia con el contador aumentado directo a la cola propia (exchange por
        // defecto) y luego se confirma el original. Si el proceso cae entre ambos pasos, el
        // original se reentrega y el inbox evita el doble efecto.
        var headers = new Dictionary<string, object?>(delivery.BasicProperties.Headers ?? new Dictionary<string, object?>(), StringComparer.Ordinal)
        {
            [MessageHeaders.Attempt] = attempt + 1,
            [MessageHeaders.LastError] = error.Message.Length > 256 ? error.Message[..256] : error.Message,
        };
        var properties = new BasicProperties(delivery.BasicProperties) { Headers = headers };

        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: settings.QueueName,
            mandatory: true,
            basicProperties: properties,
            body: delivery.Body.ToArray(),
            cancellationToken: ct);
        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
        return "retried";
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        if (_channel is not null)
        {
            await _channel.CloseAsync(cancellationToken);
            _channel.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Escuchando la cola {Queue}: {Events}")]
    private static partial void LogListening(ILogger logger, string queue, string events);

    [LoggerMessage(Level = LogLevel.Information, Message = "{EventName} {MessageId} ya lo procesó {Handler}; se descarta")]
    private static partial void LogDuplicate(ILogger logger, string eventName, Guid messageId, string handler);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{EventName} {MessageId} falló en el intento {Attempt}; nuevo intento en {DelayMs} ms")]
    private static partial void LogRetry(ILogger logger, Exception ex, string eventName, string? messageId, int attempt, double delayMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "{EventName} {MessageId} agotó {Attempt} intentos; enviado a dead letters")]
    private static partial void LogDeadLettered(ILogger logger, Exception ex, string eventName, string? messageId, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Mensaje inválido {EventName} {MessageId}: {Reason}; enviado a dead letters")]
    private static partial void LogPoison(ILogger logger, string eventName, string? messageId, string reason);
}
