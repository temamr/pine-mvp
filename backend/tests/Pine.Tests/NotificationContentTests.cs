using Pine.Shared;
using Pine.Worker;
using Xunit;

namespace Pine.Tests;

[Trait("Category", "Unit")]
public sealed class NotificationContentTests
{
    [Theory]
    [InlineData("message.sent", "message")]
    [InlineData("offer.created", "offer_response")]
    [InlineData("offer.countered", "offer_response")]
    [InlineData("offer.accepted", "offer_response")]
    [InlineData("offer.declined", "offer_response")]
    [InlineData("deal.reserved", "deal_status")]
    public void UsesOriginalNotificationTypesAndConversationLink(string eventType, string expectedType)
    {
        var message = Event(eventType);
        var notification = NotificationContent.FromEvent(message);

        Assert.Equal(expectedType, notification.Type);
        Assert.Equal(message.EventId, notification.Id);
        Assert.Equal(message.RecipientId, notification.UserId);
        Assert.Equal($"/chat/{message.ConversationId}", notification.Href);
        Assert.Equal(message.OccurredAt, notification.CreatedAt);
    }

    [Fact]
    public void RejectsUnknownEventsAndEventsAddressedToTheAuthor()
    {
        var message = Event("message.sent");
        Assert.Throws<InvalidDataException>(() => NotificationContent.FromEvent(message with { EventType = "unknown" }));
        Assert.Throws<InvalidDataException>(() => NotificationContent.FromEvent(message with { RecipientId = message.ActorId }));
    }

    private static MarketplaceEvent Event(string type) =>
        new(Guid.NewGuid(), type, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
}
