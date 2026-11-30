namespace Pine.Shared;

public sealed record MarketplaceEvent(
    Guid EventId,
    string EventType,
    Guid EntityId,
    Guid ConversationId,
    Guid ListingId,
    Guid ActorId,
    Guid RecipientId,
    DateTimeOffset OccurredAt)
{
    public const string QueueName = "pine-marketplace-events";
}
