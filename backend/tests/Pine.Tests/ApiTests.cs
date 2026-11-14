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

public sealed class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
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
    public async Task<HttpClient> Actor()
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new { email = Guid.NewGuid() + "@example.test", password = "Test-password-123!", displayName = "Test User" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", data.GetProperty("accessToken").GetString()); return client;
    }
}
public sealed class ApiTests(ApiFixture app) : IClassFixture<ApiFixture>
{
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
}
