using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Pine.Shared;
using Pine.WebApi;
using Xunit;

namespace Pine.Tests;

public sealed class NotificationApiTests(ApiFixture app) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task UsersCanOnlyReadAndUpdateTheirOwnNotifications()
    {
        using var owner = await app.Actor();
        using var stranger = await app.Actor();
        using var anonymous = app.CreateClient();
        var profile = await owner.GetFromJsonAsync<JsonElement>("/api/profile");
        var user = profile.GetProperty("id").GetGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        using (var scope = app.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PineDb>();
            foreach (var id in new[] { first, second })
                database.Notifications.Add(new Notification { Id = id, UserId = user, Type = "message", CreatedAt = DateTimeOffset.UtcNow });
            await database.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/notifications")).StatusCode);
        Assert.Equal(0, (await stranger.GetFromJsonAsync<JsonElement>("/api/notifications")).GetProperty("unreadCount").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsync($"/api/notifications/{first}/read", null)).StatusCode);
        Assert.Equal(2, (await owner.GetFromJsonAsync<JsonElement>("/api/notifications")).GetProperty("unreadCount").GetInt32());

        var marked = await owner.PutAsync($"/api/notifications/{first}/read", null);
        Assert.Equal(HttpStatusCode.OK, marked.StatusCode);
        var date = (await marked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("readAt").GetDateTimeOffset();
        var repeated = await owner.PutAsync($"/api/notifications/{first}/read", null);
        Assert.Equal(date, (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("readAt").GetDateTimeOffset());

        Assert.Equal(HttpStatusCode.NoContent, (await owner.PutAsync("/api/notifications/read", null)).StatusCode);
        var snapshot = await owner.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Equal(0, snapshot.GetProperty("unreadCount").GetInt32());
        Assert.Equal(2, snapshot.GetProperty("notifications").GetArrayLength());
    }
}
