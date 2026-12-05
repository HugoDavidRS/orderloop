using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Scalar.AspNetCore;

namespace OrderLoop.ServiceDefaults;

public static class ServiceDefaultsExtensions
{
    /// <summary>Prefijo de todos los ActivitySource y Meter propios del sistema.</summary>
    public const string TelemetryPrefix = "OrderLoop.*";

    /// <summary>
    /// Registra lo que comparten los tres servicios: su DbContext sobre PostgreSQL con nombres
    /// snake_case, OpenTelemetry, health checks, Problem Details y OpenAPI.
    /// </summary>
    public static TBuilder AddServiceDefaults<TBuilder, TDbContext>(this TBuilder builder, string connectionName, string serviceName)
        where TBuilder : IHostApplicationBuilder
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddTelemetry(serviceName);

        builder.Services.AddDbContext<TDbContext>(options => options
            .UseNpgsql(builder.Configuration.GetConnectionString(connectionName))
            .UseSnakeCaseNamingConvention());

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddProblemDetails();
        builder.Services.AddOpenApi();
        builder.Services.AddHealthChecks().AddDbContextCheck<TDbContext>("postgres", tags: ["ready"]);

        return builder;
    }

    /// <summary>
    /// Trazas, métricas y logs con OpenTelemetry. Se exportan por OTLP solo si está definida
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> (en docker compose apunta al dashboard de Aspire).
    /// </summary>
    public static TBuilder AddTelemetry<TBuilder>(this TBuilder builder, string serviceName)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceNamespace: "orderloop"))
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new SkipRootClientSpansSampler()))
                .AddSource(TelemetryPrefix)
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health", StringComparison.Ordinal))
                .AddHttpClientInstrumentation()
                .AddNpgsql())
            .WithMetrics(metrics => metrics
                .AddMeter(TelemetryPrefix)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation());

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }

        return builder;
    }

    /// <summary>Aplica migraciones si <c>Database:MigrateOnStartup</c> es true.</summary>
    public static async Task MigrateIfConfiguredAsync<TDbContext>(this WebApplication app)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TDbContext>().Database.MigrateAsync();
        }
    }

    /// <summary>Middleware de errores, OpenAPI con Scalar y endpoints de salud.</summary>
    public static WebApplication UseServiceDefaults(this WebApplication app, string title)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseExceptionHandler();
        app.UseStatusCodePages();

        app.MapOpenApi();
        app.MapScalarApiReference(options => options.WithTitle(title));

        // live: el proceso responde. ready: además llega a su base de datos.
        app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") });

        return app;
    }

    public static IEndpointConventionBuilder MapServiceInfo(this IEndpointRouteBuilder app, string service) =>
        app.MapGet("/", () => new { service, docs = "/scalar" }).ExcludeFromDescription();
}
