using RabbitMQ.Client;

namespace OrderLoop.Messaging.RabbitMq;

/// <summary>
/// Cierre acotado de canales y conexiones. Si el broker no responde al cierre a tiempo (por
/// ejemplo, porque el host se está apagando a la vez), se aborta en lugar de bloquear el apagado.
/// </summary>
internal static class ChannelShutdown
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public static async Task CloseQuietlyAsync(IChannel? channel)
    {
        if (channel is null)
        {
            return;
        }

        if (channel.IsOpen)
        {
            using var cts = new CancellationTokenSource(Timeout);
            try
            {
                await channel.CloseAsync(Constants.ReplySuccess, "apagando", abort: false, cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or RabbitMQ.Client.Exceptions.RabbitMQClientException or IOException)
            {
                await channel.AbortAsync(CancellationToken.None);
            }
        }

        channel.Dispose();
    }

    public static async Task CloseQuietlyAsync(IConnection? connection)
    {
        if (connection is null)
        {
            return;
        }

        if (connection.IsOpen)
        {
            using var cts = new CancellationTokenSource(Timeout);
            try
            {
                await connection.CloseAsync(Constants.ReplySuccess, "apagando", Timeout, abort: false, cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or RabbitMQ.Client.Exceptions.RabbitMQClientException or IOException)
            {
                await connection.AbortAsync(Constants.ReplySuccess, "apagando", Timeout);
            }
        }

        connection.Dispose();
    }
}
