using Microsoft.EntityFrameworkCore;
using OrderLoop.Contracts;
using OrderLoop.Messaging;
using OrderLoop.Orders.Features;
using OrderLoop.Orders.Persistence;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<OrdersDbContext>(options => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Orders"))
    .UseSnakeCaseNamingConvention());

builder.Services.AddMessaging<OrdersDbContext>(builder.Configuration, queueName: "orders")
    .AddHandler<StockReserved, StockReservedHandler>()
    .AddHandler<StockRejected, StockRejectedHandler>()
    .AddHandler<PaymentCaptured, PaymentCapturedHandler>()
    .AddHandler<PaymentDeclined, PaymentDeclinedHandler>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<OrdersDbContext>("postgres", tags: ["ready"]);

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.MigrateAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapOpenApi();
app.MapScalarApiReference(options => options.WithTitle("OrderLoop · Pedidos"));

app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") });

app.MapOrdersEndpoints();

await app.RunAsync();
