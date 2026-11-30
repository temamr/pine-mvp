using System.Diagnostics;
using System.Text.Json;
using Pine.Shared;
using Prometheus;
using Serilog.Context;

namespace Pine.Worker;

public sealed class NotificationJobRunner(NotificationJobs jobs, ILogger<NotificationJobRunner> logger) : BackgroundService
{
    private static readonly ActivitySource Tracing = new("Pine");
    private static readonly Gauge Pending = Metrics.CreateGauge("tasks_pending_total", "Pending notification jobs");
    private static readonly Histogram Duration = Metrics.CreateHistogram("pine_notification_job_duration_seconds",
        "Notification job processing duration");
    private static readonly Counter Completed = Metrics.CreateCounter("pine_notification_jobs_completed_total",
        "Completed notification jobs");
    private static readonly Counter Errors = Metrics.CreateCounter("pine_notification_job_errors_total",
        "Failed notification job attempts");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                for (var processed = 0; processed < 25; processed++)
                {
                    var lease = await jobs.ClaimAsync(stoppingToken);
                    if (lease is null) break;

                    await ProcessAsync(lease, stoppingToken);
                }
                Pending.Set(await jobs.CountPendingAsync(stoppingToken));
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not poll notification jobs");
            }
        }
    }

    private async Task ProcessAsync(NotificationLease lease, CancellationToken ct)
    {
        ActivityContext.TryParse(lease.TraceParent, null, out var parent);
        using var activity = Tracing.StartActivity("notification.persist", ActivityKind.Consumer, parent);
        using var correlation = LogContext.PushProperty("correlationId", lease.EventId.ToString());
        using var trace = LogContext.PushProperty("traceId", Activity.Current?.TraceId.ToString());
        using var duration = Duration.NewTimer();
        try
        {
            var message = JsonSerializer.Deserialize<MarketplaceEvent>(lease.Payload)
                ?? throw new InvalidDataException("Notification job has no event");
            if (message.EventId != lease.EventId) throw new InvalidDataException("Notification event ID does not match job ID");

            var notification = NotificationContent.FromEvent(message);
            if (await jobs.CompleteAsync(lease, notification, ct))
            {
                Completed.Inc();
                logger.LogInformation("Stored notification for event {EventId}", lease.EventId);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Errors.Inc();
            activity?.SetStatus(ActivityStatusCode.Error);
            logger.LogWarning(ex, "Notification job {EventId} failed on attempt {Attempt}", lease.EventId, lease.Attempts);
            await jobs.FailAsync(lease, ct);
        }
    }
}
