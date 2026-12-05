using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Scalar.AspNetCore;

namespace OrderLoop.ServiceDefaults;

public static class ServiceDefaultsExtensions
{
    /// <summary>
    /// Registra lo que comparten los tres servicios: su DbContext sobre PostgreSQL con nombres
    /// snake_case, health checks, Problem Details y OpenAPI.
    /// </summary>
    public static TBuilder AddServiceDefaults<TBuilder, TDbContext>(this TBuilder builder, string connectionName)
        where TBuilder : IHostApplicationBuilder
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddDbContext<TDbContext>(options => options
            .UseNpgsql(builder.Configuration.GetConnectionString(connectionName))
            .UseSnakeCaseNamingConvention());

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddProblemDetails();
        builder.Services.AddOpenApi();
        builder.Services.AddHealthChecks().AddDbContextCheck<TDbContext>("postgres", tags: ["ready"]);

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
