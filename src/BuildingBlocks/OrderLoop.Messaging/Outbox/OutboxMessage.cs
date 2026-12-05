namespace OrderLoop.Messaging.Outbox;

/// <summary>
/// Evento pendiente de publicar. Se guarda en la misma transacción que el cambio de negocio que
/// lo produjo, así que o se guardan los dos o ninguno.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; init; }

    public required string Type { get; init; }

    public required string Payload { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    /// <summary>Encabezados que viajan con el mensaje (contexto de traza, por ejemplo).</summary>
    public Dictionary<string, string> Headers { get; init; } = [];

    public DateTimeOffset? PublishedAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }
}
