using Microsoft.EntityFrameworkCore;
using OrderLoop.Contracts;

namespace OrderLoop.Messaging.Outbox;

/// <summary>Punto de entrada para publicar eventos desde el código de negocio.</summary>
public interface IOutbox
{
    /// <summary>
    /// Agrega el evento al DbContext actual. Se guarda con el siguiente SaveChanges, en la misma
    /// transacción que el resto de los cambios; no toca RabbitMQ.
    /// </summary>
    void Enqueue(IIntegrationEvent message);
}

internal sealed class Outbox<TDbContext>(TDbContext db, IEnumerable<IOutboxHeaderEnricher> enrichers) : IOutbox
    where TDbContext : DbContext
{
    public void Enqueue(IIntegrationEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var outboxMessage = new OutboxMessage
        {
            Id = message.EventId,
            Type = EventRegistry.NameOf(message.GetType()),
            Payload = EventRegistry.Serialize(message),
            OccurredAt = message.OccurredAt,
        };

        foreach (var enricher in enrichers)
        {
            enricher.Enrich(outboxMessage.Headers);
        }

        db.Set<OutboxMessage>().Add(outboxMessage);
    }
}

/// <summary>Permite agregar encabezados a cada mensaje al guardarlo (por ejemplo, la traza actual).</summary>
public interface IOutboxHeaderEnricher
{
    void Enrich(IDictionary<string, string> headers);
}
