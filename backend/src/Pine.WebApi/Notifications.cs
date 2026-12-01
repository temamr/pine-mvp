using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Pine.Shared;

namespace Pine.WebApi;

[Authorize]
[ApiController]
[Route("api/notifications")]
public sealed class NotificationsController(PineDb db) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private IQueryable<Notification> Mine => db.Notifications.Where(notification => notification.UserId == Actor);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var items = await Mine.AsNoTracking().OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id).Take(100).ToListAsync(ct);
        var unreadCount = await Mine.CountAsync(item => item.ReadAt == null, ct);
        return Ok(new { userId = Actor, notifications = items, unreadCount });
    }

    [HttpPut("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await Mine.Where(item => item.Id == id && item.ReadAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.ReadAt, now), ct);
        var item = await Mine.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPut("read")]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await Mine.Where(item => item.ReadAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.ReadAt, now), ct);
        return NoContent();
    }
}
