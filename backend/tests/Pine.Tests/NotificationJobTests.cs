using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pine.Shared;
using Pine.WebApi;
using Pine.Worker;
using Xunit;

namespace Pine.Tests;

public sealed class NotificationJobTests(ApiFixture app) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task DuplicateEventsAndExpiredLeasesProduceOneNotification()
    {
        using var recipient = await app.Actor();
        var profile = await recipient.GetFromJsonAsync<JsonElement>("/api/profile");
        var message = new MarketplaceEvent(Guid.NewGuid(), "message.sent", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), profile.GetProperty("id").GetGuid(), DateTimeOffset.UtcNow);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PineDb>();
        await using var dataSource = NpgsqlDataSource.Create(db.Database.GetConnectionString()!);
        var jobs = new NotificationJobs(dataSource);
        var ct = CancellationToken.None;
        await Task.WhenAll(jobs.EnqueueAsync(message, null, ct), jobs.EnqueueAsync(message, null, ct));
        Assert.Equal(1, await jobs.CountPendingAsync(ct));

        var claims = await Task.WhenAll(jobs.ClaimAsync(ct), jobs.ClaimAsync(ct));
        var first = Assert.Single(claims.OfType<NotificationLease>());
        Assert.Equal(1, first.Attempts);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Jobs" SET "LeaseUntil" = now() - interval '1 minute' WHERE "Id" = {message.EventId}""", ct);
        var second = Assert.IsType<NotificationLease>(await jobs.ClaimAsync(ct));
        Assert.Equal(2, second.Attempts);
        Assert.NotEqual(first.Owner, second.Owner);

        var notification = NotificationContent.FromEvent(message);
        Assert.False(await jobs.CompleteAsync(first, notification, ct));
        Assert.True(await jobs.CompleteAsync(second, notification, ct));
        await jobs.EnqueueAsync(message, null, ct);
        Assert.Null(await jobs.ClaimAsync(ct));

        var saved = Assert.Single(await db.Notifications.ToListAsync(ct));
        Assert.Equal(message.EventId, saved.Id);
        Assert.Equal(message.RecipientId, saved.UserId);
        Assert.Equal($"/chat/{message.ConversationId}", saved.Href);
        var completed = await db.Jobs.SingleAsync(job => job.Id == message.EventId, ct);
        Assert.Equal("completed", completed.Status);
        Assert.Null(completed.LeaseOwner);
        Assert.Null(completed.LeaseUntil);
    }

    [Fact]
    public async Task FailedJobsBackOffAndExhaustedLeasesBecomeTerminal()
    {
        var message = new MarketplaceEvent(Guid.NewGuid(), "offer.created", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PineDb>();
        await using var dataSource = NpgsqlDataSource.Create(db.Database.GetConnectionString()!);
        var jobs = new NotificationJobs(dataSource);
        var ct = CancellationToken.None;

        await jobs.EnqueueAsync(message, null, ct);
        var first = Assert.IsType<NotificationLease>(await jobs.ClaimAsync(ct));
        await jobs.FailAsync(first, ct);
        var delayed = await db.Jobs.AsNoTracking().SingleAsync(job => job.Id == message.EventId, ct);
        Assert.Equal("pending", delayed.Status);
        Assert.True(delayed.NextRunAt > delayed.LastUpdated);
        Assert.Null(await jobs.ClaimAsync(ct));

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Jobs" SET "Status" = 'running', "LeaseUntil" = now() - interval '1 minute', "Attempts" = {NotificationJobs.MaxAttempts} WHERE "Id" = {message.EventId}""", ct);
        Assert.Null(await jobs.ClaimAsync(ct));
        Assert.Equal("failed", await db.Jobs.Where(job => job.Id == message.EventId).Select(job => job.Status).SingleAsync(ct));
    }
}
