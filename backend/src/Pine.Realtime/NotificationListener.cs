using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Serilog.Context;

namespace Pine.Realtime;

public sealed class NotificationHub : Hub;

public sealed class NotificationListener(
    NpgsqlDataSource database, IHubContext<NotificationHub> hub, ILogger<NotificationListener> logger)
    : BackgroundService, IHealthCheck
{
    private static readonly ActivitySource Tracing = new("Pine");
    private sealed record NotificationSignal(Guid UserId, Guid EventId, string? TraceParent);
    private volatile bool listening;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
        => Task.FromResult(listening ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Database subscription offline"));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Database notification subscription interrupted");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        await using var connection = await database.OpenConnectionAsync(ct);
        var signals = new HashSet<NotificationSignal>();
        connection.Notification += (_, notification) =>
        {
            if (Guid.TryParse(notification.Payload, out var userId))
            {
                signals.Add(new NotificationSignal(userId, Guid.Empty, null));
                return;
            }

            try
            {
                var signal = JsonSerializer.Deserialize<NotificationSignal>(notification.Payload);
                if (signal is { UserId: var recipient } && recipient != Guid.Empty) signals.Add(signal);
            }
            catch (JsonException)
            {
                logger.LogWarning("Ignored an invalid PostgreSQL notification");
            }
        };
        try
        {
            await using var listen = new NpgsqlCommand("LISTEN pine_notifications_changed", connection);
            await listen.ExecuteNonQueryAsync(ct);
            listening = true;
            await hub.Clients.All.SendAsync("NotificationsChanged", cancellationToken: ct);

            while (!ct.IsCancellationRequested)
            {
                await connection.WaitAsync(TimeSpan.FromSeconds(10), ct);
                foreach (var signal in signals)
                {
                    ActivityContext.TryParse(signal.TraceParent, null, out var parent);
                    using var activity = Tracing.StartActivity("notification.signalr", ActivityKind.Producer, parent);
                    using var correlation = LogContext.PushProperty("correlationId", signal.EventId.ToString());
                    using var trace = LogContext.PushProperty("traceId", activity?.TraceId.ToString());
                    await hub.Clients.User(signal.UserId.ToString()).SendAsync("NotificationsChanged", cancellationToken: ct);
                    logger.LogDebug("Sent notification change signal");
                }
                signals.Clear();
            }
        }
        finally
        {
            listening = false;
        }
    }
}
