using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OrderLoop.Contracts;
using OrderLoop.Messaging.Outbox;
using OrderLoop.Orders.Domain;
using OrderLoop.Orders.Persistence;

namespace OrderLoop.Orders.Features;

internal static class OrdersEndpoints
{
    public const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapOrdersEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/orders").WithTags("Pedidos");

        orders.MapPost("/", PlaceOrder)
            .WithName("PlaceOrder")
            .WithSummary("Registra un pedido")
            .WithDescription(
                "Devuelve 202: el pedido queda Pending y se confirma o rechaza de forma asíncrona. " +
                "Con el encabezado Idempotency-Key, repetir la petición devuelve el pedido original con 200.");

        orders.MapGet("/{id:guid}", GetOrder).WithName("GetOrder").WithSummary("Consulta un pedido");

        orders.MapGet("/", ListOrders).WithName("ListOrders").WithSummary("Lista pedidos con filtros y paginación");

        app.MapGet("/products", ListProducts).WithTags("Catálogo").WithName("ListProducts").WithSummary("Catálogo activo");

        return app;
    }

    internal static async Task<Results<Accepted<OrderResponse>, Ok<OrderResponse>, ValidationProblem, ProblemHttpResult>> PlaceOrder(
        PlaceOrderRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        OrdersDbContext db,
        IOutbox outbox,
        TimeProvider clock,
        CancellationToken ct)
    {
        var errors = PlaceOrderValidator.Validate(request, idempotencyKey);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (idempotencyKey is not null)
        {
            var existing = await FindByIdempotencyKey(db, idempotencyKey, ct);
            if (existing is not null)
            {
                return TypedResults.Ok(OrderResponse.From(existing));
            }
        }

        var skus = request.Lines!.Select(l => l.Sku!).Distinct().ToList();
        var products = await db.Products.AsNoTracking()
            .Where(p => skus.Contains(p.Sku) && p.Active)
            .ToDictionaryAsync(p => p.Sku, ct);

        var unknown = skus.Where(s => !products.ContainsKey(s)).ToList();
        if (unknown.Count > 0)
        {
            return TypedResults.Problem(
                title: "Producto no disponible",
                detail: $"No existen o no están activos: {string.Join(", ", unknown)}.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        var order = Order.Place(
            Guid.CreateVersion7(),
            request.CustomerId!,
            request.Lines!.Select(l => new OrderLine(l.Sku!, l.Quantity, products[l.Sku!].Price)),
            idempotencyKey,
            clock.GetUtcNow());

        db.Orders.Add(order);

        // El evento se guarda en la misma transacción que el pedido: no hay pedido sin evento
        // ni evento sin pedido, aunque RabbitMQ esté caído en este momento.
        outbox.Enqueue(new OrderPlaced(
            Guid.CreateVersion7(),
            order.CreatedAt,
            order.Id,
            order.CustomerId,
            order.Total,
            [.. order.Lines.Select(l => new OrderPlacedLine(l.Sku, l.Quantity))]));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (idempotencyKey is not null && ex.IsUniqueViolation())
        {
            // Otra petición con la misma llave ganó la carrera: se devuelve la suya.
            db.ChangeTracker.Clear();
            var winner = await FindByIdempotencyKey(db, idempotencyKey, ct);
            return TypedResults.Ok(OrderResponse.From(winner!));
        }

        OrdersTelemetry.OrderPlaced();
        return TypedResults.Accepted($"/orders/{order.Id}", OrderResponse.From(order));
    }

    internal static async Task<Results<Ok<OrderResponse>, NotFound>> GetOrder(Guid id, OrdersDbContext db, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct);
        return order is null ? TypedResults.NotFound() : TypedResults.Ok(OrderResponse.From(order));
    }

    internal static async Task<Results<Ok<PagedResponse<OrderResponse>>, ValidationProblem>> ListOrders(
        OrdersDbContext db,
        CancellationToken ct,
        string? customerId = null,
        string? status = null,
        int page = 1,
        int pageSize = 20)
    {
        var errors = new Dictionary<string, string[]>();
        OrderStatus? statusFilter = null;
        if (status is not null)
        {
            if (Enum.TryParse<OrderStatus>(status, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            {
                statusFilter = parsed;
            }
            else
            {
                errors["status"] = [$"Valores válidos: {string.Join(", ", Enum.GetNames<OrderStatus>())}."];
            }
        }

        if (page < 1)
        {
            errors["page"] = ["Debe ser 1 o mayor."];
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = [$"Debe estar entre 1 y {MaxPageSize}."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var query = db.Orders.AsNoTracking();
        if (customerId is not null)
        {
            query = query.Where(o => o.CustomerId == customerId);
        }

        if (statusFilter is not null)
        {
            query = query.Where(o => o.Status == statusFilter);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return TypedResults.Ok(new PagedResponse<OrderResponse>([.. items.Select(OrderResponse.From)], page, pageSize, total));
    }

    internal static async Task<Ok<List<ProductResponse>>> ListProducts(OrdersDbContext db, CancellationToken ct)
    {
        var products = await db.Products.AsNoTracking()
            .Where(p => p.Active)
            .OrderBy(p => p.Sku)
            .Select(p => new ProductResponse(p.Sku, p.Name, p.Price))
            .ToListAsync(ct);
        return TypedResults.Ok(products);
    }

    private static Task<Order?> FindByIdempotencyKey(OrdersDbContext db, string key, CancellationToken ct) =>
        db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.IdempotencyKey == key, ct);
}
