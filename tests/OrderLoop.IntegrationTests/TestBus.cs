using System.Text;
using OrderLoop.Contracts;
using RabbitMQ.Client;

namespace OrderLoop.IntegrationTests;

/// <summary>Cliente AMQP mínimo para que las pruebas publiquen y lean mensajes directamente.</summary>
public sealed class TestBus : IAsyncDisposable
{
    private readonly IConnection _connection;
    private readonly IChannel _channel;

    private TestBus(IConnection connection, IChannel channel, string exchange)
    {
        _connection = connection;
        _channel = channel;
        Exchange = exchange;
    }

    public string Exchange { get; }

    public static async Task<TestBus> ConnectAsync(string connectionString, string exchange)
    {
        var connection = await new ConnectionFactory { Uri = new Uri(connectionString) }.CreateConnectionAsync();
        var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclareAsync(exchange, ExchangeType.Topic, durable: true, autoDelete: false);
        return new TestBus(connection, channel, exchange);
    }

    /// <summary>Crea una cola temporal que recibe una copia de los eventos indicados.</summary>
    public async Task<string> SpyAsync(params string[] routingKeys)
    {
        var queue = (await _channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true)).QueueName;
        foreach (var key in routingKeys)
        {
            await _channel.QueueBindAsync(queue, Exchange, key);
        }

        return queue;
    }

    public Task PublishAsync(IIntegrationEvent message, Guid? messageId = null) =>
        PublishRawAsync(EventRegistry.NameOf(message.GetType()), EventRegistry.Serialize(message), messageId ?? message.EventId);

    public async Task PublishRawAsync(string type, string body, Guid messageId)
    {
        var properties = new BasicProperties { MessageId = messageId.ToString(), Type = type, ContentType = "application/json" };
        await _channel.BasicPublishAsync(Exchange, type, mandatory: false, properties, Encoding.UTF8.GetBytes(body));
    }

    public async Task<BasicGetResult?> GetAsync(string queue, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (DateTime.UtcNow < deadline)
        {
            var result = await _channel.BasicGetAsync(queue, autoAck: true);
            if (result is not null)
            {
                return result;
            }

            await Task.Delay(100);
        }

        return null;
    }

    public async Task<uint> CountAsync(string queue) => (await _channel.QueueDeclarePassiveAsync(queue)).MessageCount;

    public async Task WaitForQueueAsync(string queue)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (true)
        {
            // Un canal aparte: QueueDeclarePassive cierra el canal si la cola no existe.
            await using var probe = await _connection.CreateChannelAsync();
            try
            {
                await probe.QueueDeclarePassiveAsync(queue);
                return;
            }
            catch (RabbitMQ.Client.Exceptions.OperationInterruptedException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(100);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _channel.CloseAsync();
        _channel.Dispose();
        await _connection.CloseAsync();
        _connection.Dispose();
    }
}
