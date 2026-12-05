using OrderLoop.Contracts;
using OrderLoop.Messaging;
using OrderLoop.Orders.Features;
using OrderLoop.Orders.Persistence;
using OrderLoop.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults<WebApplicationBuilder, OrdersDbContext>("Orders", serviceName: "orders");

builder.Services.AddMessaging<OrdersDbContext>(builder.Configuration, queueName: "orders")
    .AddHandler<StockReserved, StockReservedHandler>()
    .AddHandler<StockRejected, StockRejectedHandler>()
    .AddHandler<PaymentCaptured, PaymentCapturedHandler>()
    .AddHandler<PaymentDeclined, PaymentDeclinedHandler>();

var app = builder.Build();

await app.MigrateIfConfiguredAsync<OrdersDbContext>();
app.UseServiceDefaults("OrderLoop · Pedidos");
app.MapServiceInfo("orders");
app.MapOrdersEndpoints();

await app.RunAsync();
