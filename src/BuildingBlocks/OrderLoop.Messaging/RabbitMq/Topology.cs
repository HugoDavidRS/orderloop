using RabbitMQ.Client;

namespace OrderLoop.Messaging.RabbitMq;

/// <summary>
/// Declaraciones idempotentes: cada servicio declara el exchange común y su propia cola, con su
/// cola de dead letters. Volver a declararlas con los mismos argumentos no cambia nada.
/// </summary>
internal static class Topology
{
    public static async Task DeclareExchangesAsync(IChannel channel, MessagingOptions options, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(options.Exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(options.DeadLetterExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: ct);
    }

    public static async Task DeclareQueueAsync(
        IChannel channel,
        MessagingOptions options,
        IEnumerable<string> routingKeys,
        CancellationToken ct)
    {
        await DeclareExchangesAsync(channel, options, ct);

        await channel.QueueDeclareAsync(options.DeadLetterQueueName, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(options.DeadLetterQueueName, options.DeadLetterExchange, options.DeadLetterQueueName, cancellationToken: ct);

        var arguments = new Dictionary<string, object?>
        {
            ["x-queue-type"] = "quorum",
            ["x-dead-letter-exchange"] = options.DeadLetterExchange,
            ["x-dead-letter-routing-key"] = options.DeadLetterQueueName,
        };
        await channel.QueueDeclareAsync(options.QueueName, durable: true, exclusive: false, autoDelete: false, arguments, cancellationToken: ct);

        foreach (var key in routingKeys)
        {
            await channel.QueueBindAsync(options.QueueName, options.Exchange, key, cancellationToken: ct);
        }
    }
}
