namespace OrderLoop.Contracts;

/// <summary>
/// Evento que cruza la frontera de un servicio. <see cref="EventId"/> viaja como MessageId de
/// AMQP y es la llave de deduplicación del lado consumidor.
/// </summary>
public interface IIntegrationEvent
{
    Guid EventId { get; }

    DateTimeOffset OccurredAt { get; }
}

/// <summary>Nombre estable del evento en el bus; también es la routing key.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class EventNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
