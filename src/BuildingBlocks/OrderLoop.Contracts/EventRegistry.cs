using System.Collections.Frozen;
using System.Reflection;
using System.Text.Json;

namespace OrderLoop.Contracts;

/// <summary>Traduce entre el nombre del evento en el bus, su tipo .NET y su JSON.</summary>
public static class EventRegistry
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly FrozenDictionary<string, Type> ByName = typeof(IIntegrationEvent).Assembly
        .GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IIntegrationEvent).IsAssignableFrom(t))
        .ToFrozenDictionary(NameOf, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Names => ByName.Keys;

    public static string NameOf<TEvent>()
        where TEvent : IIntegrationEvent => NameOf(typeof(TEvent));

    public static string NameOf(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return eventType.GetCustomAttribute<EventNameAttribute>()?.Name
            ?? throw new InvalidOperationException($"{eventType.Name} no tiene [EventName].");
    }

    public static bool TryGetType(string name, out Type eventType) =>
        ByName.TryGetValue(name, out eventType!);

    public static string Serialize(IIntegrationEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return JsonSerializer.Serialize(message, message.GetType(), JsonOptions);
    }

    public static IIntegrationEvent Deserialize(Type eventType, ReadOnlySpan<byte> json) =>
        (IIntegrationEvent?)JsonSerializer.Deserialize(json, eventType, JsonOptions)
            ?? throw new JsonException($"El cuerpo de {eventType.Name} es null.");
}
