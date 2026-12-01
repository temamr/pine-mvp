using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Pine.Realtime;

public sealed class NotificationHub : Hub;

public sealed class NotificationListener(
    NpgsqlDataSource database, IHubContext<NotificationHub> hub, ILogger<NotificationListener> logger)
    : BackgroundService, IHealthCheck
{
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
        var recipients = new HashSet<Guid>();
        connection.Notification += (_, notification) =>
        {
            if (Guid.TryParse(notification.Payload, out var userId)) recipients.Add(userId);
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
                foreach (var userId in recipients)
                    await hub.Clients.User(userId.ToString()).SendAsync("NotificationsChanged", cancellationToken: ct);
                recipients.Clear();
            }
        }
        finally
        {
            listening = false;
        }
    }
}
