using OrderLoop.Contracts;
using OrderLoop.Messaging;
using OrderLoop.Payments.Domain;
using OrderLoop.Payments.Features;
using OrderLoop.Payments.Persistence;
using OrderLoop.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults<WebApplicationBuilder, PaymentsDbContext>("Payments", serviceName: "payments");

builder.Services.Configure<FakeGatewayOptions>(builder.Configuration.GetSection(FakeGatewayOptions.SectionName));
builder.Services.AddSingleton<IPaymentGateway, FakePaymentGateway>();

builder.Services.AddMessaging<PaymentsDbContext>(builder.Configuration, queueName: "payments")
    .AddHandler<StockReserved, StockReservedHandler>();

var app = builder.Build();

await app.MigrateIfConfiguredAsync<PaymentsDbContext>();
app.UseServiceDefaults("OrderLoop · Pagos");
app.MapServiceInfo("payments");
app.MapPaymentsEndpoints();

await app.RunAsync();
