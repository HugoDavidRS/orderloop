using OrderLoop.Contracts;

namespace OrderLoop.Messaging;

/// <summary>
/// Reacciona a un evento. El manejador solo modifica entidades del DbContext (y puede encolar
/// eventos con <see cref="Outbox.IOutbox"/>); el consumidor guarda todo en una transacción junto
/// con el registro del inbox. No debe llamar a SaveChanges.
/// </summary>
public interface IIntegrationEventHandler<in TEvent>
    where TEvent : IIntegrationEvent
{
    Task HandleAsync(TEvent message, CancellationToken ct);
}

internal sealed record HandlerRegistration(Type EventType, Type HandlerType, string EventName)
{
    public string HandlerName => HandlerType.Name;

    public Task InvokeAsync(IServiceProvider services, IIntegrationEvent message, CancellationToken ct)
    {
        var handler = services.GetService(HandlerType)
            ?? throw new InvalidOperationException($"{HandlerType.Name} no está registrado.");
        var method = typeof(IIntegrationEventHandler<>).MakeGenericType(EventType).GetMethod("HandleAsync")!;
        return (Task)method.Invoke(handler, [message, ct])!;
    }
}
