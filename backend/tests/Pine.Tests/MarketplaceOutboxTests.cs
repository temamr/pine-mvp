using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pine.WebApi;
using Xunit;

namespace Pine.Tests;

public sealed class OfflineBrokerFixture : ApiFixture
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddMarketplaceOutbox(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["RabbitMq:Host"] = "127.0.0.1",
                ["RabbitMq:VirtualHost"] = "pine_outbox_test_unavailable",
                ["RabbitMq:Username"] = "pine_test",
                ["RabbitMq:Password"] = "pine_test"
            }).Build()));
    }
}

public sealed class MarketplaceOutboxTests(OfflineBrokerFixture app) : IClassFixture<OfflineBrokerFixture>
{
    [Fact]
    public async Task ChatAndOfferEventsAreStoredWhileBrokerIsUnavailable()
    {
        using var seller = await app.Actor();
        using var buyer = await app.Actor();
        var listingId = await CreatedId(await seller.PostAsJsonAsync("/api/listings", new
        {
            categoryId = Guid.Parse("10000000-0000-0000-0000-000000000001"),
            title = "Example phone",
            description = "A sufficiently detailed listing description",
            price = 100,
            condition = "good",
            location = "Dubai"
        }));
        Assert.Equal(HttpStatusCode.NoContent, (await seller.PostAsync($"/api/listings/{listingId}/publish", null)).StatusCode);
        var conversationId = await CreatedId(await buyer.PostAsJsonAsync("/api/conversations", new { listingId }));
        var path = $"/api/conversations/{conversationId}";
        var messageId = await CreatedId(await buyer.PostAsJsonAsync($"{path}/messages", new { text = "Available?" }));
        var offerId = await CreatedId(await buyer.PostAsJsonAsync($"{path}/offers", new { amount = 80 }));
        var response = await seller.PostAsync($"{path}/offers/{offerId}/accept", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.PostAsync($"{path}/offers/{offerId}/accept", null)).StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PineDb>();
        Assert.True(await db.ChatMessages.AnyAsync(message => message.Id == messageId));
        Assert.Equal("reserved", (await db.Listings.FindAsync(listingId))!.Status);
        var queued = await db.Set<OutboxMessage>().OrderBy(message => message.SequenceNumber).ToListAsync();
        Assert.Equal(4, queued.Count);
        var eventTypes = new List<string>();
        foreach (var entry in queued)
        {
            using var envelope = JsonDocument.Parse(entry.Body);
            var payload = envelope.RootElement.GetProperty("message");
            eventTypes.Add(payload.GetProperty("eventType").GetString()!);
            Assert.Equal(conversationId, payload.GetProperty("conversationId").GetGuid());
            Assert.Equal(entry.MessageId, payload.GetProperty("eventId").GetGuid());
            Assert.NotEqual(payload.GetProperty("actorId").GetGuid(), payload.GetProperty("recipientId").GetGuid());
        }
        Assert.Equal(new[] { "message.sent", "offer.created", "deal.reserved", "offer.accepted" }, eventTypes);
    }

    private static async Task<Guid> CreatedId(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
}
