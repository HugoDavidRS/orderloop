using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(OrderLoop.IntegrationTests.Infrastructure))]

namespace OrderLoop.IntegrationTests;

/// <summary>
/// Un PostgreSQL y un RabbitMQ reales (Testcontainers) para toda la corrida. Cada prueba pide
/// bases de datos y un exchange propios, así que no comparten estado aunque compartan servidores.
/// </summary>
public sealed class Infrastructure : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4-management-alpine").Build();

    public string RabbitConnectionString => _rabbit.GetConnectionString();

    public async ValueTask InitializeAsync() =>
        await Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync());

    public async ValueTask DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await _rabbit.DisposeAsync();
    }

    public async Task<string> CreateDatabaseAsync(string prefix)
    {
        var name = $"{prefix}_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await command.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = name }.ConnectionString;
    }

    /// <summary>Configuración de mensajería aislada: exchange y colas con un sufijo único.</summary>
    public Dictionary<string, string?> MessagingSettings(string suffix) => new()
    {
        ["Messaging:ConnectionString"] = RabbitConnectionString,
        ["Messaging:Exchange"] = $"orderloop.events.{suffix}",
        ["Messaging:DeadLetterExchange"] = $"orderloop.dlx.{suffix}",
        ["Messaging:QueueSuffix"] = suffix,
        ["Messaging:MaxAttempts"] = "3",
        ["Messaging:RetryBaseDelay"] = "00:00:00.050",
        ["Messaging:OutboxPollInterval"] = "00:00:00.100",
    };
}

/// <summary>Levanta un servicio en memoria apuntando a la infraestructura de las pruebas.</summary>
public sealed class ServiceFactory<TEntryPoint>(IReadOnlyDictionary<string, string?> settings)
    : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }
}

public static class Eventually
{
    /// <summary>Repite la condición hasta que se cumpla o pase el tiempo límite.</summary>
    public static async Task<T> HappensAsync<T>(Func<Task<T>> probe, Func<T, bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        T value;
        while (true)
        {
            value = await probe();
            if (condition(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(100);
        }
    }
}
