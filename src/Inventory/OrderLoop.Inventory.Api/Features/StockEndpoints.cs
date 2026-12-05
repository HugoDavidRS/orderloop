using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using OrderLoop.Inventory.Domain;
using OrderLoop.Inventory.Persistence;

namespace OrderLoop.Inventory.Features;

public sealed record StockResponse(string Sku, int Available, int Reserved)
{
    public static StockResponse From(StockItem item) => new(item.Sku, item.Available, item.Reserved);
}

public sealed record RestockRequest(int Available);

public sealed record ReservationResponse(Guid OrderId, string Status, IReadOnlyList<ReservationLine> Lines, DateTimeOffset UpdatedAt);

internal static class StockEndpoints
{
    public static IEndpointRouteBuilder MapStockEndpoints(this IEndpointRouteBuilder app)
    {
        var stock = app.MapGroup("/stock").WithTags("Existencias");
        stock.MapGet("/", ListStock).WithName("ListStock").WithSummary("Existencias de todos los SKU");
        stock.MapGet("/{sku}", GetStock).WithName("GetStock").WithSummary("Existencias de un SKU");
        stock.MapPut("/{sku}", Restock).WithName("Restock").WithSummary("Fija las unidades disponibles de un SKU");

        app.MapGet("/reservations/{orderId:guid}", GetReservation)
            .WithTags("Reservas").WithName("GetReservation").WithSummary("Reserva hecha para un pedido");
        return app;
    }

    internal static async Task<Ok<List<StockResponse>>> ListStock(InventoryDbContext db, CancellationToken ct) =>
        TypedResults.Ok(await db.Stock.AsNoTracking().OrderBy(s => s.Sku)
            .Select(s => new StockResponse(s.Sku, s.Available, s.Reserved)).ToListAsync(ct));

    internal static async Task<Results<Ok<StockResponse>, NotFound>> GetStock(string sku, InventoryDbContext db, CancellationToken ct)
    {
        var item = await db.Stock.AsNoTracking().FirstOrDefaultAsync(s => s.Sku == sku, ct);
        return item is null ? TypedResults.NotFound() : TypedResults.Ok(StockResponse.From(item));
    }

    internal static async Task<Results<Ok<StockResponse>, NotFound, ValidationProblem>> Restock(
        string sku, RestockRequest request, InventoryDbContext db, CancellationToken ct)
    {
        if (request.Available is < 0 or > 1_000_000)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["available"] = ["Debe estar entre 0 y 1000000."] });
        }

        var item = await db.Stock.FirstOrDefaultAsync(s => s.Sku == sku, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        item.Restock(request.Available);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(StockResponse.From(item));
    }

    internal static async Task<Results<Ok<ReservationResponse>, NotFound>> GetReservation(Guid orderId, InventoryDbContext db, CancellationToken ct)
    {
        var r = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(x => x.OrderId == orderId, ct);
        return r is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new ReservationResponse(r.OrderId, r.Status.ToString(), r.Lines, r.UpdatedAt));
    }
}
