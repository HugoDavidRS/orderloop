using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderLoop.Messaging.RabbitMq;

namespace OrderLoop.Messaging.Outbox;

/// <summary>
/// Lee el outbox en lotes y publica en RabbitMQ. Usa <c>FOR UPDATE SKIP LOCKED</c>, así que
/// varias réplicas del servicio pueden despachar a la vez sin publicar dos veces la misma fila.
/// La entrega es al menos una vez: si el proceso muere después de publicar y antes de marcar la
/// fila, el mensaje se vuelve a publicar y el inbox del consumidor lo descarta.
/// </summary>
internal sealed partial class OutboxDispatcher<TDbContext>(
    IServiceScopeFactory scopes,
    RabbitMqPublisher publisher,
    IOptions<MessagingOptions> options,
    TimeProvider clock,
    ILogger<OutboxDispatcher<TDbContext>> logger) : BackgroundService
    where TDbContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var published = 0;
            try
            {
                published = await DispatchBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogBatchFailed(logger, ex);
            }

            // Lote lleno: probablemente hay más pendientes, se sigue sin esperar.
            if (published < options.Value.OutboxBatchSize)
            {
                try
                {
                    await Task.Delay(options.Value.OutboxPollInterval, clock, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    internal async Task<int> DispatchBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.Set<OutboxMessage>()
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE published_at IS NULL
                ORDER BY occurred_at
                LIMIT {options.Value.OutboxBatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        var published = 0;
        foreach (var message in batch)
        {
            // El span de publicación continúa la traza que originó el evento (la petición HTTP o
            // el mensaje que se estaba procesando) y su contexto viaja al consumidor.
            using var activity = MessagingTelemetry.StartPublish(message, options.Value.Exchange);
            var headers = new Dictionary<string, string>(message.Headers, StringComparer.Ordinal);
            if (activity is not null)
            {
                MessagingTelemetry.Inject(activity.Context, headers);
            }

            try
            {
                await publisher.PublishAsync(message, headers, ct);
                message.PublishedAt = clock.GetUtcNow();
                published++;

                var type = new KeyValuePair<string, object?>("messaging.rabbitmq.destination.routing_key", message.Type);
                MessagingTelemetry.Published.Add(1, type);
                MessagingTelemetry.OutboxDelay.Record((message.PublishedAt.Value - message.OccurredAt).TotalMilliseconds, type);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                activity?.AddException(ex);
                // Se corta el lote para no adelantar mensajes posteriores al que falló.
                message.Attempts++;
                message.LastError = Truncate(ex.Message, 512);
                LogPublishFailed(logger, ex, message.Type, message.Id, message.Attempts);
                break;
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return published;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló un lote del outbox")]
    private static partial void LogBatchFailed(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo publicar {Type} {MessageId} (intento {Attempts}); se reintentará")]
    private static partial void LogPublishFailed(ILogger logger, Exception ex, string type, Guid messageId, int attempts);
}
