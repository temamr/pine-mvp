using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pine.Shared;

namespace Pine.Worker;

public sealed record NotificationLease(Guid EventId, string Owner, int Attempts, string Payload, string? TraceParent);

public sealed class NotificationJobs(NpgsqlDataSource database)
{
    public const int MaxAttempts = 5;

    public async Task EnqueueAsync(MarketplaceEvent message, string? traceParent, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO "Jobs" ("Id", "Status", "Attempts", "LastUpdated", "NextRunAt", "NotificationPayload", "TraceParent")
            VALUES (@id, 'pending', 0, now(), now(), @payload, @trace)
            ON CONFLICT ("Id") DO NOTHING
            """);
        command.Parameters.AddWithValue("id", message.EventId);
        command.Parameters.AddWithValue("payload", JsonSerializer.Serialize(message));
        command.Parameters.AddWithValue("trace", NpgsqlDbType.Text, (object?)traceParent ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<NotificationLease?> ClaimAsync(CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            WITH exhausted AS (
                SELECT "Id" FROM "Jobs"
                WHERE "Status" = 'running' AND "LeaseUntil" <= now() AND "Attempts" >= @max
                  AND "NotificationPayload" IS NOT NULL
                ORDER BY "LeaseUntil" LIMIT 100 FOR UPDATE SKIP LOCKED
            ), mark_failed AS (
                UPDATE "Jobs" job
                SET "Status" = 'failed', "LeaseOwner" = NULL, "LeaseUntil" = NULL, "LastUpdated" = now()
                FROM exhausted WHERE job."Id" = exhausted."Id"
            ), candidate AS (
                SELECT "Id" FROM "Jobs"
                WHERE "NotificationPayload" IS NOT NULL AND "Attempts" < @max
                  AND (("Status" = 'pending' AND "NextRunAt" <= now())
                       OR ("Status" = 'running' AND "LeaseUntil" <= now()))
                ORDER BY "NextRunAt", "Id"
                LIMIT 1 FOR UPDATE SKIP LOCKED
            )
            UPDATE "Jobs" job
            SET "Status" = 'running', "Attempts" = "Attempts" + 1,
                "LeaseOwner" = @owner, "LeaseUntil" = now() + interval '30 seconds', "LastUpdated" = now()
            FROM candidate WHERE job."Id" = candidate."Id"
            RETURNING job."Id", job."Attempts", job."NotificationPayload", job."TraceParent"
            """);
        var owner = Guid.NewGuid().ToString("N");
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("max", MaxAttempts);
        await using var result = await command.ExecuteReaderAsync(ct);
        if (!await result.ReadAsync(ct)) return null;

        return new NotificationLease(result.GetGuid(0), owner, result.GetInt32(1), result.GetString(2),
            result.IsDBNull(3) ? null : result.GetString(3));
    }

    public async Task<bool> CompleteAsync(NotificationLease lease, Notification notification, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            WITH completed AS (
                UPDATE "Jobs"
                SET "Status" = 'completed', "LeaseOwner" = NULL, "LeaseUntil" = NULL, "LastUpdated" = now()
                WHERE "Id" = @id AND "Status" = 'running' AND "LeaseOwner" = @owner AND "LeaseUntil" > now()
                RETURNING "Id"
            ), saved AS (
                INSERT INTO "Notifications" ("Id", "UserId", "Type", "Title", "Body", "Href", "CreatedAt")
                SELECT "Id", @user, @type, @title, @body, @href, @created FROM completed
                ON CONFLICT ("Id") DO NOTHING
            )
            SELECT EXISTS (SELECT 1 FROM completed)
            """);
        command.Parameters.AddWithValue("id", lease.EventId);
        command.Parameters.AddWithValue("owner", lease.Owner);
        command.Parameters.AddWithValue("user", notification.UserId);
        command.Parameters.AddWithValue("type", notification.Type);
        command.Parameters.AddWithValue("title", notification.Title);
        command.Parameters.AddWithValue("body", notification.Body);
        command.Parameters.AddWithValue("href", notification.Href);
        command.Parameters.AddWithValue("created", notification.CreatedAt.ToUniversalTime());
        return await command.ExecuteScalarAsync(ct) is true;
    }

    public async Task FailAsync(NotificationLease lease, CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            UPDATE "Jobs"
            SET "Status" = CASE WHEN "Attempts" >= @max THEN 'failed' ELSE 'pending' END,
                "NextRunAt" = now() + @delay, "LastUpdated" = now(), "LeaseOwner" = NULL, "LeaseUntil" = NULL
            WHERE "Id" = @id AND "Status" = 'running' AND "LeaseOwner" = @owner AND "LeaseUntil" > now()
            """);
        command.Parameters.AddWithValue("id", lease.EventId);
        command.Parameters.AddWithValue("owner", lease.Owner);
        command.Parameters.AddWithValue("max", MaxAttempts);
        command.Parameters.AddWithValue("delay", TimeSpan.FromSeconds(Math.Pow(2, lease.Attempts)));
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> CountPendingAsync(CancellationToken ct)
    {
        await using var command = database.CreateCommand("""
            SELECT count(*) FROM "Jobs" WHERE "Status" = 'pending' AND "NotificationPayload" IS NOT NULL
            """);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }
}
