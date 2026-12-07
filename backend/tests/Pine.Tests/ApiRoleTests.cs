using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Pine.Tests;

public sealed class ApiRoleTests(ApiFixture app) : IClassFixture<ApiFixture>
{
    [Theory]
    [InlineData("Accounts", 401, 404, 404, 404)]
    [InlineData("Catalog", 404, 200, 404, 404)]
    [InlineData("Conversations", 404, 404, 401, 404)]
    [InlineData("Notifications", 404, 404, 404, 401)]
    public async Task EachRoleServesOnlyItsOwnRoutes(string role, int profile, int categories, int conversations, int notifications)
    {
        using var host = app.WithWebHostBuilder(builder => builder.UseSetting("Pine:Role", role));
        using var client = host.CreateClient();
        Assert.Equal((HttpStatusCode)profile, (await client.GetAsync("/api/profile")).StatusCode);
        Assert.Equal((HttpStatusCode)categories, (await client.GetAsync("/api/categories")).StatusCode);
        Assert.Equal((HttpStatusCode)conversations, (await client.GetAsync("/api/conversations")).StatusCode);
        Assert.Equal((HttpStatusCode)notifications, (await client.GetAsync("/api/notifications")).StatusCode);
    }

    [Fact]
    public async Task GatewayRetainsTheAggregateOpenApiDocumentWithoutLocalBusinessRoutes()
    {
        using var host = app.WithWebHostBuilder(builder => builder.UseSetting("Pine:Role", "Gateway"));
        using var client = host.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");
        foreach (var route in new[] { "/api/profile", "/api/categories", "/api/conversations", "/api/notifications" })
            Assert.True(paths.TryGetProperty(route, out _), route);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }
}
