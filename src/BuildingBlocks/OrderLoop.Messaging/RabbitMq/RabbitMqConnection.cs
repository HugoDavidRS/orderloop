using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace OrderLoop.Messaging.RabbitMq;

/// <summary>
/// Una conexión AMQP por proceso, creada al primer uso. Si el broker todavía no responde
/// (por ejemplo, al levantar docker compose) reintenta con espera creciente.
/// </summary>
internal sealed partial class RabbitMqConnection(
    IOptions<MessagingOptions> options,
    IHostEnvironmentName environment,
    ILogger<RabbitMqConnection> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            var factory = new ConnectionFactory
            {
                Uri = new Uri(options.Value.ConnectionString),
                ClientProvidedName = environment.Name,
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true,
            };

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    _connection = await factory.CreateConnectionAsync(ct);
                    LogConnected(logger, factory.Endpoint.ToString());
                    return _connection;
                }
                catch (BrokerUnreachableException ex) when (attempt < 30)
                {
                    LogUnreachable(logger, ex, attempt);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(attempt, 5)), ct);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.CloseAsync();
            _connection.Dispose();
        }

        _gate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Conectado a RabbitMQ en {Endpoint}")]
    private static partial void LogConnected(ILogger logger, string endpoint);

    [LoggerMessage(Level = LogLevel.Warning, Message = "RabbitMQ no responde (intento {Attempt}); reintentando")]
    private static partial void LogUnreachable(ILogger logger, Exception ex, int attempt);
}

/// <summary>Nombre lógico del proceso, visible en la consola de RabbitMQ.</summary>
internal interface IHostEnvironmentName
{
    string Name { get; }
}

internal sealed class HostEnvironmentName(string name) : IHostEnvironmentName
{
    public string Name { get; } = name;
}
