using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using OrderLoop.Payments.Domain;
using OrderLoop.Payments.Persistence;

namespace OrderLoop.Payments.Features;

public sealed record PaymentResponse(
    Guid Id,
    Guid OrderId,
    string CustomerId,
    decimal Amount,
    string Status,
    string? ProviderReference,
    string? DeclineReason,
    DateTimeOffset CreatedAt)
{
    public static PaymentResponse From(Payment p) =>
        new(p.Id, p.OrderId, p.CustomerId, p.Amount, p.Status.ToString(), p.ProviderReference, p.DeclineReason, p.CreatedAt);
}

internal static class PaymentsEndpoints
{
    public static IEndpointRouteBuilder MapPaymentsEndpoints(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/payments").WithTags("Pagos");
        payments.MapGet("/{orderId:guid}", GetByOrder).WithName("GetPayment").WithSummary("Cobro de un pedido");
        payments.MapGet("/", List).WithName("ListPayments").WithSummary("Últimos cobros, opcionalmente por estado");
        return app;
    }

    internal static async Task<Results<Ok<PaymentResponse>, NotFound>> GetByOrder(Guid orderId, PaymentsDbContext db, CancellationToken ct)
    {
        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.OrderId == orderId, ct);
        return payment is null ? TypedResults.NotFound() : TypedResults.Ok(PaymentResponse.From(payment));
    }

    internal static async Task<Results<Ok<List<PaymentResponse>>, ValidationProblem>> List(
        PaymentsDbContext db, CancellationToken ct, string? status = null, int limit = 50)
    {
        PaymentStatus? filter = null;
        if (status is not null)
        {
            if (!Enum.TryParse<PaymentStatus>(status, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["Valores válidos: Captured, Declined."] });
            }

            filter = parsed;
        }

        if (limit is < 1 or > 200)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["limit"] = ["Debe estar entre 1 y 200."] });
        }

        var query = db.Payments.AsNoTracking();
        if (filter is not null)
        {
            query = query.Where(p => p.Status == filter);
        }

        var items = await query.OrderByDescending(p => p.CreatedAt).Take(limit).ToListAsync(ct);
        return TypedResults.Ok(items.Select(PaymentResponse.From).ToList());
    }
}
