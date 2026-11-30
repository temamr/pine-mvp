using System.Diagnostics;
using MassTransit;
using Pine.Shared;
using LogContext = Serilog.Context.LogContext;

namespace Pine.Worker;

public sealed class MarketplaceEventConsumer(NotificationJobs jobs) : IConsumer<MarketplaceEvent>
{
    public async Task Consume(ConsumeContext<MarketplaceEvent> context)
    {
        var message = context.Message;
        _ = NotificationContent.FromEvent(message);
        using var correlation = LogContext.PushProperty("correlationId",
            (context.CorrelationId ?? message.EventId).ToString());
        using var trace = LogContext.PushProperty("traceId", Activity.Current?.TraceId.ToString());
        await jobs.EnqueueAsync(message, Activity.Current?.Id, context.CancellationToken);
    }
}

public static class NotificationContent
{
    public static Notification FromEvent(MarketplaceEvent message)
    {
        if (message.EventId == Guid.Empty || message.EntityId == Guid.Empty
            || message.ConversationId == Guid.Empty || message.ListingId == Guid.Empty
            || message.RecipientId == Guid.Empty || message.ActorId == Guid.Empty
            || message.ActorId == message.RecipientId || message.OccurredAt == default)
            throw new InvalidDataException("Invalid marketplace event identifiers");

        var (type, title, body) = message.EventType switch
        {
            "message.sent" => ("message", "Новое сообщение", "В чате появилось новое сообщение."),
            "offer.created" => ("offer_response", "Новое предложение", "Покупатель предложил цену."),
            "offer.countered" => ("offer_response", "Встречное предложение", "Собеседник предложил другую цену."),
            "offer.accepted" => ("offer_response", "Предложение принято", "Собеседник принял предложение."),
            "offer.declined" => ("offer_response", "Предложение отклонено", "Собеседник отклонил предложение."),
            "deal.reserved" => ("deal_status", "Товар в резерве", "Товар зарезервирован по принятому предложению."),
            _ => throw new InvalidDataException("Unknown marketplace event type")
        };

        return new Notification
        {
            Id = message.EventId,
            UserId = message.RecipientId,
            Type = type,
            Title = title,
            Body = body,
            Href = $"/chat/{message.ConversationId}",
            CreatedAt = message.OccurredAt
        };
    }
}
