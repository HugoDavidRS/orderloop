using OrderLoop.Contracts;
using OrderLoop.Inventory.Features;
using OrderLoop.Inventory.Persistence;
using OrderLoop.Messaging;
using OrderLoop.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults<WebApplicationBuilder, InventoryDbContext>("Inventory", serviceName: "inventory");

builder.Services.AddMessaging<InventoryDbContext>(builder.Configuration, queueName: "inventory")
    .AddHandler<OrderPlaced, OrderPlacedHandler>()
    .AddHandler<PaymentCaptured, PaymentCapturedHandler>()
    .AddHandler<PaymentDeclined, PaymentDeclinedHandler>();

var app = builder.Build();

await app.MigrateIfConfiguredAsync<InventoryDbContext>();
app.UseServiceDefaults("OrderLoop · Inventario");
app.MapServiceInfo("inventory");
app.MapStockEndpoints();

await app.RunAsync();
