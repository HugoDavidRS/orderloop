using System.Text;

namespace OrderLoop.Messaging.RabbitMq;

internal static class MessageHeaders
{
    /// <summary>Número de intento de esta entrega, empezando en 1.</summary>
    public const string Attempt = "x-attempt";

    /// <summary>Último error, para quien revise la cola de dead letters.</summary>
    public const string LastError = "x-last-error";

    /// <summary>RabbitMQ entrega los encabezados de texto como byte[].</summary>
    public static string? GetString(IDictionary<string, object?>? headers, string key) =>
        headers is not null && headers.TryGetValue(key, out var value)
            ? value switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                string text => text,
                null => null,
                _ => value.ToString(),
            }
            : null;

    public static int GetAttempt(IDictionary<string, object?>? headers) =>
        headers is not null && headers.TryGetValue(Attempt, out var value)
            ? value switch
            {
                int i => i,
                long l => (int)l,
                byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
                _ => 1,
            }
            : 1;

    /// <summary>Espera exponencial: base, 2×base, 4×base… con tope de 30 s.</summary>
    public static TimeSpan RetryDelay(TimeSpan baseDelay, int failedAttempt)
    {
        var factor = 1L << Math.Clamp(failedAttempt - 1, 0, 16);
        var ticks = Math.Min(baseDelay.Ticks * factor, TimeSpan.FromSeconds(30).Ticks);
        return TimeSpan.FromTicks(ticks);
    }
}
