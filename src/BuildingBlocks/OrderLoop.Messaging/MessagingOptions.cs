namespace OrderLoop.Messaging;

public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>URI AMQP, por ejemplo <c>amqp://guest:guest@localhost:5672/</c>.</summary>
    public string ConnectionString { get; set; } = "amqp://guest:guest@localhost:5672/";

    /// <summary>Exchange topic donde todos los servicios publican sus eventos.</summary>
    public string Exchange { get; set; } = "orderloop.events";

    /// <summary>Exchange al que RabbitMQ envía los mensajes rechazados (dead letters).</summary>
    public string DeadLetterExchange { get; set; } = "orderloop.dlx";

    /// <summary>
    /// Sufijo opcional para el nombre de la cola. Sirve para aislar entornos que comparten broker,
    /// como las pruebas de integración.
    /// </summary>
    public string? QueueSuffix { get; set; }

    /// <summary>Cola propia del servicio. La asigna el servicio al registrar la mensajería.</summary>
    public string QueueName { get; set; } = string.Empty;

    /// <summary>Mensajes sin confirmar que RabbitMQ entrega a la vez a este consumidor.</summary>
    public ushort PrefetchCount { get; set; } = 16;

    /// <summary>Mensajes que el consumidor procesa en paralelo.</summary>
    public ushort ConsumerConcurrency { get; set; } = 4;

    /// <summary>Intentos totales antes de mandar un mensaje a la cola de dead letters.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Espera antes del segundo intento; se duplica en cada intento siguiente.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Cada cuánto revisa el despachador si hay mensajes pendientes en el outbox.</summary>
    public TimeSpan OutboxPollInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    public int OutboxBatchSize { get; set; } = 50;

    public string DeadLetterQueueName => $"{QueueName}.dlq";
}
