using Microsoft.Extensions.Diagnostics.HealthChecks;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

namespace Pine.WebApi;

internal static class ApiGateway
{
    private const string CorrelationHeader = "X-Correlation-ID";

    internal static void AddGateway(this WebApplicationBuilder builder)
    {
        var services = new (string Name, string[] Routes)[]
        {
            ("accounts", ["/api/auth/{**path}", "/api/profile"]),
            ("catalog", ["/api/categories", "/api/listings/{**path}", "/api/media/{**path}", "/api/favorites/{**path}"]),
            ("conversations", ["/api/conversations/{**path}"]),
            ("notifications", ["/api/notifications/{**path}"])
        };

        var routes = new List<RouteConfig>();
        var clusters = new List<ClusterConfig>();
        var readiness = builder.Services.AddHealthChecks();
        builder.Services.AddHttpClient();
        foreach (var (name, paths) in services)
        {
            var address = new Uri(builder.Configuration[$"Upstreams:{name}"] ?? $"http://{name}:80/");
            readiness.Add(new HealthCheckRegistration(name, provider => new UpstreamHealth(
                provider.GetRequiredService<IHttpClientFactory>(), new Uri(address, "/health/ready")), null,
                tags: null, timeout: TimeSpan.FromSeconds(2)));
            clusters.Add(new ClusterConfig
            {
                ClusterId = name,
                Destinations = new Dictionary<string, DestinationConfig> { [name] = new() { Address = address.AbsoluteUri } }
            });
            foreach (var path in paths)
                routes.Add(new RouteConfig { RouteId = path, ClusterId = name, Match = new RouteMatch { Path = path } });
        }

        builder.Services.AddReverseProxy().LoadFromMemory(routes, clusters).AddTransforms(transforms =>
        {
            transforms.AddRequestTransform(transform =>
            {
                var correlationId = transform.HttpContext.Response.Headers[CorrelationHeader].ToString();
                transform.HttpContext.Request.Headers[CorrelationHeader] = correlationId;
                transform.ProxyRequest.Headers.Remove(CorrelationHeader);
                transform.ProxyRequest.Headers.TryAddWithoutValidation(CorrelationHeader, correlationId);
                return ValueTask.CompletedTask;
            });
            transforms.AddResponseTransform(transform =>
            {
                transform.HttpContext.Response.Headers[CorrelationHeader] = transform.HttpContext.Request.Headers[CorrelationHeader];
                return ValueTask.CompletedTask;
            });
        });
    }

    private sealed class UpstreamHealth(IHttpClientFactory clients, Uri address) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
        {
            using var client = clients.CreateClient();
            using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return response.IsSuccessStatusCode
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy($"Upstream returned HTTP {(int)response.StatusCode}");
        }
    }
}
