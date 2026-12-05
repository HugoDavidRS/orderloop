using System.Text;
using Microsoft.Extensions.Options;
using OrderLoop.Messaging.Outbox;
using RabbitMQ.Client;

namespace OrderLoop.Messaging.RabbitMq;

/// <summary>
/// Publica con confirmaciones del broker: <see cref="PublishAsync"/> termina solo cuando
/// RabbitMQ aceptó el mensaje en una cola. Si nadie lo puede enrutar, lanza excepción y el
/// mensaje se queda en el outbox para el siguiente intento.
/// </summary>
internal sealed class RabbitMqPublisher(RabbitMqConnection connection, IOptions<MessagingOptions> options) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChannel? _channel;

    public async Task PublishAsync(OutboxMessage message, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var channel = await GetChannelAsync(ct);
            var amqpHeaders = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, value) in headers)
            {
                amqpHeaders[key] = value;
            }

            var properties = new BasicProperties
            {
                MessageId = message.Id.ToString(),
                Type = message.Type,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds()),
                Headers = amqpHeaders,
            };

            await channel.BasicPublishAsync(
                options.Value.Exchange,
                routingKey: message.Type,
                mandatory: true,
                basicProperties: properties,
                body: Encoding.UTF8.GetBytes(message.Payload),
                cancellationToken: ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        var conn = await connection.GetAsync(ct);
        _channel = await conn.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            ct);
        await Topology.DeclareExchangesAsync(_channel, options.Value, ct);
        return _channel;
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.CloseAsync();
            _channel.Dispose();
        }

        _gate.Dispose();
    }
}
