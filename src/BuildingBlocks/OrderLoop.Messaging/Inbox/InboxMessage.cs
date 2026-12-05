namespace OrderLoop.Messaging.Inbox;

/// <summary>
/// Registro de un mensaje ya procesado por un manejador. La llave (MessageId, Handler) hace que
/// una entrega duplicada se detecte dentro de la misma transacción que aplica el cambio.
/// </summary>
public sealed class InboxMessage
{
    public Guid MessageId { get; init; }

    public required string Handler { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}
