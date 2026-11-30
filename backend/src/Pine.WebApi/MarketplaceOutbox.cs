using MassTransit;
using Pine.Shared;

namespace Pine.WebApi;

public sealed class MarketplaceOutbox(ISendEndpointProvider? sender = null)
{
    private static readonly Uri Destination = new($"queue:{MarketplaceEvent.QueueName}");

    public async Task Enqueue(string eventType, Guid entityId, Guid conversationId, Guid listingId,
        Guid actorId, Guid recipientId, CancellationToken ct)
    {
        if (sender is null) return;

        var message = new MarketplaceEvent(Guid.NewGuid(), eventType, entityId, conversationId, listingId,
            actorId, recipientId, DateTimeOffset.UtcNow);
        var endpoint = await sender.GetSendEndpoint(Destination);
        await endpoint.Send(message, context => context.MessageId = message.EventId, ct);
    }
}

public static class MarketplaceMessaging
{
    public static void AddMarketplaceOutbox(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<MarketplaceOutbox>();
        var host = configuration["RabbitMq:Host"];
        if (string.IsNullOrWhiteSpace(host)) return;

        var username = configuration["RabbitMq:Username"]
            ?? throw new InvalidOperationException("RabbitMq__Username is required");
        var password = configuration["RabbitMq:Password"]
            ?? throw new InvalidOperationException("RabbitMq__Password is required");

        var port = configuration.GetValue<ushort?>("RabbitMq:Port") ?? 5672;

        services.AddMassTransit(bus =>
        {
            bus.AddEntityFrameworkOutbox<PineDb>(outbox =>
            {
                outbox.UsePostgres();
                outbox.UseBusOutbox();
            });
            bus.UsingRabbitMq((_, rabbit) =>
            {
                rabbit.Host(host, port, configuration["RabbitMq:VirtualHost"] ?? "/", connection =>
                {
                    connection.Username(username);
                    connection.Password(password);
                });
            });
        });
    }
}
