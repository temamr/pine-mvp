using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Pine.Worker;

public sealed class WorkerDatabaseHealth(NpgsqlDataSource database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        await using var command = database.CreateCommand("""
            SELECT to_regclass('"Jobs"') IS NOT NULL AND to_regclass('"Notifications"') IS NOT NULL
            """);
        return await command.ExecuteScalarAsync(cancellationToken) is true
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Worker storage schema is missing");
    }
}
