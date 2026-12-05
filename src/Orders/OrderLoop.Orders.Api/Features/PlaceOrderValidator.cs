using System.Text.RegularExpressions;
using OrderLoop.Orders.Domain;

namespace OrderLoop.Orders.Features;

/// <summary>
/// Validación de forma de la petición. Las reglas que requieren datos (SKU existente, precio)
/// se revisan después contra el catálogo.
/// </summary>
internal static partial class PlaceOrderValidator
{
    public const int MaxQuantity = 100;
    public const int MaxIdempotencyKeyLength = 64;

    [GeneratedRegex("^[A-Za-z0-9_.@-]{3,64}$")]
    private static partial Regex CustomerIdPattern();

    [GeneratedRegex("^[A-Z]{3}-[0-9]{3}$")]
    private static partial Regex SkuPattern();

    public static Dictionary<string, string[]> Validate(PlaceOrderRequest request, string? idempotencyKey)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.CustomerId) || !CustomerIdPattern().IsMatch(request.CustomerId))
        {
            errors["customerId"] = ["Debe tener de 3 a 64 caracteres: letras, dígitos, '_', '.', '@' o '-'."];
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            errors["lines"] = ["El pedido debe tener al menos una línea."];
        }
        else if (request.Lines.Count > Order.MaxLines)
        {
            errors["lines"] = [$"Máximo {Order.MaxLines} líneas por pedido."];
        }
        else
        {
            for (var i = 0; i < request.Lines.Count; i++)
            {
                var line = request.Lines[i];
                if (line.Sku is null || !SkuPattern().IsMatch(line.Sku))
                {
                    errors[$"lines[{i}].sku"] = ["Formato esperado: AAA-000."];
                }

                if (line.Quantity is < 1 or > MaxQuantity)
                {
                    errors[$"lines[{i}].quantity"] = [$"Debe estar entre 1 y {MaxQuantity}."];
                }
            }
        }

        if (idempotencyKey is not null &&
            (idempotencyKey.Length == 0 || idempotencyKey.Length > MaxIdempotencyKeyLength))
        {
            errors["Idempotency-Key"] = [$"Debe tener de 1 a {MaxIdempotencyKeyLength} caracteres."];
        }

        return errors;
    }
}
