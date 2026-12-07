using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pine.WebApi;
using Xunit;
namespace Pine.Tests;

public class ApiFixture : WebApplicationFactory<PineDb>, IAsyncLifetime
{
    public string Database { get; } = "pine_test_" + Guid.NewGuid().ToString("N");
    public string MediaRoot { get; } = Path.Combine(Path.GetTempPath(), "pine-media-" + Guid.NewGuid().ToString("N"));
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var connection = Environment.GetEnvironmentVariable("PINE_TEST_DATABASE") ?? throw new InvalidOperationException("Set PINE_TEST_DATABASE to a PostgreSQL admin connection; tests create/drop an isolated database");
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(connection) { Database = Database };
        builder.UseEnvironment("Testing").ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = cs.ConnectionString,
            ["Jwt:Key"] = "test-only-key-32-bytes-minimum-xxxxxxxxxxx",
            ["Media:Root"] = MediaRoot
        }));
    }
    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope(); await scope.ServiceProvider.GetRequiredService<PineDb>().Database.MigrateAsync();
    }
    async Task IAsyncLifetime.DisposeAsync()
    {
        using (var scope = Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<PineDb>().Database.EnsureDeletedAsync();
        await DisposeAsync(); if (Directory.Exists(MediaRoot)) Directory.Delete(MediaRoot, true);
    }
    public async Task<HttpClient> Actor(string displayName = "Test User")
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email = Guid.NewGuid() + "@example.test", password = "Test-password-123!", displayName });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", data.GetProperty("accessToken").GetString()); return client;
    }
}
public sealed class ApiTests(ApiFixture app) : IClassFixture<ApiFixture>
{
    private static readonly Guid Category = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static ListingRequest Draft(decimal price = 123.45m) => new("Example phone", "A sufficiently detailed description of an excellent phone", price, Category, "good", "Dubai");
    [Fact]
    public async Task AuthAndProfileProtectPrivateData()
    {
        using var anon = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync("/api/auth/register", new { email = "invalid", password = "short", displayName = "X" })).StatusCode);
        var email = Guid.NewGuid() + "@example.test";
        var registration = new { email, password = "Test-password-123!", displayName = "My Name" };
        Assert.Equal(HttpStatusCode.Created, (await anon.PostAsJsonAsync("/api/auth/register", registration)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await anon.PostAsJsonAsync("/api/auth/register", registration)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/auth/login", new { email, password = "wrong" })).StatusCode);
        var login = await anon.PostAsJsonAsync("/api/auth/login", new { email, password = registration.password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        anon.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.NoContent, (await anon.PutAsJsonAsync("/api/profile", new { displayName = "Updated Name" })).StatusCode);
        var profile = await anon.GetStringAsync("/api/profile"); Assert.Contains("Updated Name", profile); Assert.DoesNotContain("password", profile, StringComparison.OrdinalIgnoreCase);
        anon.DefaultRequestHeaders.Authorization = new("Bearer", token + "invalid");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/profile")).StatusCode);
    }
    [Fact]
    public async Task ListingCrudValidatesOwnerAndSurvivesNewClient()
    {
        using var owner = await app.Actor(); using var other = await app.Actor(); using var anon = app.CreateClient();
        var create = await owner.PostAsJsonAsync("/api/listings", Draft()); Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid(); var url = "/api/listings/" + id;
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync(url, Draft())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(url, Draft(-1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/listings", Draft() with { CategoryId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/listings", Draft() with { Condition = "bad" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/listings", Draft(1.001m))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PutAsJsonAsync(url, Draft(99))).StatusCode);
        using var fresh = app.CreateClient(); fresh.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;
        Assert.Contains("99", await fresh.GetStringAsync(url));
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/api/listings?mine=true")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(url)).StatusCode);
    }
    [Fact]
    public async Task CatalogFiltersFavoritesAndMediaWorkAgainstPostgres()
    {
        using var owner = await app.Actor(); using var other = await app.Actor(); using var anon = app.CreateClient();
        var created = await owner.PostAsJsonAsync("/api/listings", Draft() with { Title = "Example Камера" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var form = new MultipartFormDataContent(); var bytes = new ByteArrayContent([137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0]); bytes.Headers.ContentType = new("image/png"); form.Add(bytes, "file", "../../phone.png");
        var upload = await owner.PostAsync($"/api/listings/{id}/images", form); Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var mediaUrl = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(mediaUrl)).StatusCode); Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(mediaUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsync($"/api/listings/{id}/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync($"/api/listings/{id}/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync(mediaUrl)).StatusCode);
        var detail = await anon.GetFromJsonAsync<JsonElement>($"/api/listings/{id}");
        Assert.False(string.IsNullOrWhiteSpace(detail.GetProperty("seller").GetProperty("displayName").GetString()));
        Assert.False(detail.GetProperty("seller").TryGetProperty("email", out _));
        var found = await anon.GetFromJsonAsync<JsonElement>("/api/listings?query=Example&minPrice=100&maxPrice=200&condition=good&location=Dubai&sort=price_low&pageSize=1");
        Assert.True(found.GetProperty("total").GetInt32() >= 1); Assert.Equal(1, found.GetProperty("items").GetArrayLength());
        var localized = await anon.GetFromJsonAsync<JsonElement>("/api/listings?query=" + Uri.EscapeDataString("камера"));
        Assert.Equal(id, localized.GetProperty("items")[0].GetProperty("id").GetGuid());
        var literal = await anon.GetFromJsonAsync<JsonElement>("/api/listings?query=%25");
        Assert.Equal(0, literal.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.GetAsync("/api/listings?pageSize=1000")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.GetAsync("/api/listings?sort=unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await other.PutAsync("/api/favorites/" + id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await other.PutAsync("/api/favorites/" + id, null)).StatusCode);
        var favorites = await other.GetFromJsonAsync<JsonElement>("/api/favorites"); Assert.Equal(1, favorites.GetProperty("total").GetInt32());
        Assert.Equal(mediaUrl, favorites.GetProperty("covers").GetProperty(id.ToString()).GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await other.DeleteAsync("/api/favorites/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/health/ready")).StatusCode);
        Assert.Contains("http_request", await anon.GetStringAsync("/metrics"));
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/api/categories")).StatusCode);
    }

    [Fact]
    public async Task BuyerAndSellerCanChatAndHideTheirOwnConversation()
    {
        using var seller = await app.Actor();
        using var buyer = await app.Actor();
        using var stranger = await app.Actor();
        var create = await seller.PostAsJsonAsync("/api/listings", Draft());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var listingId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var input = new { listingId };
        Assert.Equal(HttpStatusCode.NotFound, (await buyer.PostAsJsonAsync("/api/conversations", input)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await seller.PostAsync($"/api/listings/{listingId}/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await seller.PostAsJsonAsync("/api/conversations", input)).StatusCode);
        var started = await buyer.PostAsJsonAsync("/api/conversations", input);
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        var id = (await started.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var repeated = await buyer.PostAsJsonAsync("/api/conversations", input);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(id, (await repeated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        var url = $"/api/conversations/{id}";
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.PostAsJsonAsync(url + "/messages", new { text = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync(url + "/messages", new { text = "Hello" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url + "/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await buyer.PostAsJsonAsync(url + "/messages", new { text = " Still available? " })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await seller.PostAsJsonAsync(url + "/messages", new { text = "Yes" })).StatusCode);
        var messages = await seller.GetFromJsonAsync<JsonElement>(url + "/messages?pageSize=1");
        Assert.Equal("Yes", messages[0].GetProperty("text").GetString());
        var earlier = await buyer.GetFromJsonAsync<JsonElement>(url + "/messages?page=2&pageSize=1");
        Assert.Equal("Still available?", earlier[0].GetProperty("text").GetString());

        using var form = new MultipartFormDataContent();
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        using var bytes = new ByteArrayContent(png);
        bytes.Headers.ContentType = new("image/png");
        form.Add(bytes, "file", "photo.png");
        var uploaded = await seller.PostAsync(url + "/images", form);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var messageId = (await uploaded.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var imagePath = url + "/images/" + messageId;
        Assert.Equal(png, await buyer.GetByteArrayAsync(imagePath));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(imagePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsync(url + "/hidden", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await buyer.PutAsync(url + "/hidden", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await buyer.PutAsync(url + "/hidden", null)).StatusCode);
        Assert.Equal(0, (await buyer.GetFromJsonAsync<JsonElement>("/api/conversations")).GetArrayLength());
        Assert.Equal(1, (await seller.GetFromJsonAsync<JsonElement>("/api/conversations")).GetArrayLength());
    }

    [Fact]
    public async Task NegotiationReservesOneDealEvenForCompetingBuyers()
    {
        using var seller = await app.Actor();
        using var buyer = await app.Actor();
        using var rival = await app.Actor();
        using var stranger = await app.Actor();
        var listing = await CreatedId(await seller.PostAsJsonAsync("/api/listings", Draft()));
        Assert.Equal(HttpStatusCode.NoContent, (await seller.PostAsync($"/api/listings/{listing}/publish", null)).StatusCode);
        var first = await CreatedId(await buyer.PostAsJsonAsync("/api/conversations", new { listingId = listing }));
        var second = await CreatedId(await rival.PostAsJsonAsync("/api/conversations", new { listingId = listing }));
        var url = $"/api/conversations/{first}/offers";
        var rivalUrl = $"/api/conversations/{second}/offers";
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.PostAsJsonAsync(url, new { amount = 90 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.PostAsJsonAsync(url, new { amount = 90.001m })).StatusCode);
        var rejected = await CreatedId(await buyer.PostAsJsonAsync(url, new { amount = 80 }));
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.PostAsync($"{url}/{rejected}/decline", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await seller.PostAsync($"{url}/{rejected}/decline", null)).StatusCode);
        var offer = await CreatedId(await buyer.PostAsJsonAsync(url, new { amount = 90 }));
        Assert.Equal(HttpStatusCode.Conflict, (await buyer.PostAsJsonAsync(url, new { amount = 91 })).StatusCode);
        var counter = await CreatedId(await seller.PostAsJsonAsync($"{url}/{offer}/counter", new { amount = 95 }));
        Assert.Equal(HttpStatusCode.Conflict, (await seller.PostAsync($"{url}/{offer}/accept", null)).StatusCode);
        var competing = await CreatedId(await rival.PostAsJsonAsync(rivalUrl, new { amount = 96 }));
        var acceptCounter = $"{url}/{counter}/accept";
        var acceptRival = $"{rivalUrl}/{competing}/accept";
        var results = await Task.WhenAll(buyer.PostAsync(acceptCounter, null), seller.PostAsync(acceptRival, null));
        var winner = Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var deal = (await winner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deal");
        var repeat = winner == results[0] ? await buyer.PostAsync(acceptCounter, null) : await seller.PostAsync(acceptRival, null);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(deal.GetProperty("id").GetGuid(),
            (await repeat.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deal").GetProperty("id").GetGuid());
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PineDb>();
        Assert.Equal(1, await db.Deals.CountAsync(d => d.ListingId == listing));
        Assert.Equal("reserved", (await db.Listings.SingleAsync(l => l.Id == listing)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await seller.DeleteAsync($"/api/listings/{listing}")).StatusCode);
        var history = await buyer.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(3, history.GetArrayLength());
    }

    [Fact]
    public async Task ConversationListReturnsOnlyTheCounterpartDisplayNameForEachParticipant()
    {
        using var seller = await app.Actor("Seller from Pine");
        using var buyer = await app.Actor("Buyer from Pine");
        using var stranger = await app.Actor("Independent user");
        var listing = await CreatedId(await seller.PostAsJsonAsync("/api/listings", Draft()));
        Assert.Equal(HttpStatusCode.NoContent, (await seller.PostAsync($"/api/listings/{listing}/publish", null)).StatusCode);
        var conversation = await CreatedId(await buyer.PostAsJsonAsync("/api/conversations", new { listingId = listing }));

        const string endpoint = "/api/conversations?page=1&pageSize=50";
        var sellerList = await seller.GetFromJsonAsync<JsonElement[]>(endpoint);
        var buyerList = await buyer.GetFromJsonAsync<JsonElement[]>(endpoint);
        var sellerRow = Assert.Single(sellerList!);
        var buyerRow = Assert.Single(buyerList!);
        Assert.Equal(conversation, sellerRow.GetProperty("id").GetGuid());
        Assert.Equal(conversation, buyerRow.GetProperty("id").GetGuid());
        Assert.Equal("Buyer from Pine", sellerRow.GetProperty("counterpartName").GetString());
        Assert.Equal("Seller from Pine", buyerRow.GetProperty("counterpartName").GetString());
        Assert.False(sellerRow.TryGetProperty("email", out _));
        Assert.False(buyerRow.TryGetProperty("email", out _));
        Assert.Empty((await stranger.GetFromJsonAsync<JsonElement[]>(endpoint))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.GetAsync("/api/conversations?pageSize=101")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await seller.PutAsync($"/api/conversations/{conversation}/hidden", null)).StatusCode);
        Assert.Empty((await seller.GetFromJsonAsync<JsonElement[]>(endpoint))!);
        Assert.Single((await buyer.GetFromJsonAsync<JsonElement[]>(endpoint))!);
    }

    private static async Task<Guid> CreatedId(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
}
