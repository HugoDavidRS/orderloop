using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OrderLoop.Contracts;
using OrderLoop.Messaging.Outbox;
using OrderLoop.Messaging.RabbitMq;

namespace OrderLoop.Messaging;

public static class MessagingServiceCollectionExtensions
{
    /// <summary>
    /// Registra outbox, despachador y consumidor para el servicio. <paramref name="queueName"/> es
    /// la cola propia del servicio en RabbitMQ.
    /// </summary>
    public static MessagingBuilder AddMessaging<TDbContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string queueName)
        where TDbContext : DbContext
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);

        services.AddOptions<MessagingOptions>()
            .Bind(configuration.GetSection(MessagingOptions.SectionName))
            .Configure(o => o.QueueName = string.IsNullOrEmpty(o.QueueSuffix) ? queueName : $"{queueName}.{o.QueueSuffix}")
            .Validate(o => o.MaxAttempts >= 1 && o.OutboxBatchSize >= 1, "Messaging: MaxAttempts y OutboxBatchSize deben ser 1 o mayor.");

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IHostEnvironmentName>(new HostEnvironmentName(queueName));
        services.TryAddSingleton<RabbitMqConnection>();
        services.TryAddSingleton<RabbitMqPublisher>();
        services.TryAddScoped<IOutbox, Outbox<TDbContext>>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutboxHeaderEnricher, TraceContextEnricher>());

        services.AddHostedService<OutboxDispatcher<TDbContext>>();
        services.AddHostedService<RabbitMqConsumer<TDbContext>>();

        return new MessagingBuilder(services);
    }
}

public sealed class MessagingBuilder(IServiceCollection services)
{
    public IServiceCollection Services { get; } = services;

    public MessagingBuilder AddHandler<TEvent, THandler>()
        where TEvent : IIntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
    {
        Services.AddScoped<THandler>();
        Services.AddSingleton(new HandlerRegistration(typeof(TEvent), typeof(THandler), EventRegistry.NameOf<TEvent>()));
        return this;
    }
}
