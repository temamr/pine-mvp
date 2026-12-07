using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Pine.WebApi;

public sealed class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ListingId { get; set; }
    public Guid BuyerId { get; set; }
    public Guid SellerId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid SenderId { get; set; }
    public string? Text { get; set; }
    public string? ContentType { get; set; }
    public byte[]? Image { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public const int MaxImageBytes = 5 * 1024 * 1024;
}

public sealed class HiddenConversation
{
    public Guid ConversationId { get; set; }
    public Guid UserId { get; set; }
}

[ApiController, Authorize, Route("api/conversations")]
public sealed class ChatController(PineDb db, MarketplaceOutbox outbox) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private IQueryable<Conversation> Accessible => db.Conversations
        .Where(c => c.BuyerId == Actor || c.SellerId == Actor);

    [HttpPost]
    public async Task<IActionResult> Start(StartConversation input, CancellationToken ct)
    {
        var listing = await db.Listings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.ListingId, ct);
        if (listing is null || listing.Status is not ("published" or "reserved"))
            return NotFound();
        if (listing.SellerId == Actor)
            return BadRequest();
        var existing = await db.Conversations.SingleOrDefaultAsync(
            x => x.BuyerId == Actor && x.ListingId == input.ListingId, ct);
        if (existing is not null)
            return Ok(existing);

        var conversation = new Conversation { ListingId = listing.Id, BuyerId = Actor, SellerId = listing.SellerId };
        db.Conversations.Add(conversation);
        db.Record("conversation.started", conversation.Id, Actor);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { ConstraintName: "IX_Conversations_ListingId_BuyerId", SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Ok(await db.Conversations.AsNoTracking().SingleAsync(
                x => x.BuyerId == Actor && x.ListingId == input.ListingId, ct));
        }
        return StatusCode(StatusCodes.Status201Created, conversation);
    }

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct, int page = 1, int pageSize = 20)
    {
        if (!ValidPage(page, pageSize)) return BadRequest();
        var actor = Actor;
        var items = await Accessible.AsNoTracking()
            .Where(c => !db.HiddenConversations.Any(h => h.ConversationId == c.Id && h.UserId == actor))
            .OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(c => new
            {
                c.Id,
                c.ListingId,
                c.BuyerId,
                c.SellerId,
                c.CreatedAt,
                counterpartName = db.Users.Where(u => u.Id == (c.BuyerId == actor ? c.SellerId : c.BuyerId))
                    .Select(u => u.DisplayName).FirstOrDefault()
            }).ToListAsync(ct);
        return Ok(items);
    }

    [HttpGet("{id:guid}/messages")]
    public async Task<IActionResult> Messages(Guid id, CancellationToken ct, int page = 1, int pageSize = 20)
    {
        if (!ValidPage(page, pageSize)) return BadRequest();
        if (!await Accessible.AnyAsync(c => c.Id == id, ct)) return NotFound();
        var items = await db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == id)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(m => new { m.Id, m.SenderId, m.Text, m.CreatedAt, hasImage = m.ContentType != null })
            .ToListAsync(ct);
        return Ok(items);
    }

    [HttpPost("{id:guid}/messages")]
    public async Task<IActionResult> Send(Guid id, SendChatMessage input, CancellationToken ct)
    {
        var message = new ChatMessage { ConversationId = id, SenderId = Actor, Text = input.Text.Trim() };
        return await Save(message, ct);
    }

    [HttpPost("{id:guid}/images"), RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Upload(Guid id, IFormFile file, CancellationToken ct)
    {
        if (!await Accessible.AnyAsync(c => c.Id == id, ct)) return NotFound();
        if (file.Length is < 12 or > ChatMessage.MaxImageBytes) return BadRequest();
        await using var input = file.OpenReadStream();
        var bytes = new byte[(int)file.Length];
        await input.ReadExactlyAsync(bytes, ct);
        var mime = MediaController.ImageType(bytes);
        if (mime is null || file.ContentType != mime) return BadRequest();

        var message = new ChatMessage
        {
            ConversationId = id,
            SenderId = Actor,
            ContentType = mime,
            Image = bytes
        };
        return await Save(message, ct);
    }

    [HttpGet("{id:guid}/images/{messageId:guid}")]
    public async Task<IActionResult> Image(Guid id, Guid messageId, CancellationToken ct)
    {
        var accessible = Accessible;
        var attachment = await db.ChatMessages.AsNoTracking()
            .Where(m => m.Id == messageId && m.ConversationId == id && m.ContentType != null)
            .Where(m => accessible.Any(c => c.Id == m.ConversationId))
            .Select(m => new { m.Image, m.ContentType }).SingleOrDefaultAsync(ct);
        if (attachment?.Image is null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(attachment.Image, attachment.ContentType!);
    }

    [HttpPut("{id:guid}/hidden")]
    public async Task<IActionResult> Hide(Guid id, CancellationToken ct)
    {
        if (!await Accessible.AnyAsync(c => c.Id == id, ct)) return NotFound();
        var actor = Actor;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO "HiddenConversations" ("ConversationId", "UserId") VALUES ({id}, {actor}) ON CONFLICT DO NOTHING""", ct);
        return NoContent();
    }

    private async Task<IActionResult> Save(ChatMessage message, CancellationToken ct)
    {
        var participants = await Accessible.AsNoTracking().Where(c => c.Id == message.ConversationId)
            .Select(c => new { c.BuyerId, c.SellerId, c.ListingId }).SingleOrDefaultAsync(ct);
        if (participants is null) return NotFound();

        var recipient = participants.BuyerId == Actor ? participants.SellerId : participants.BuyerId;
        await outbox.Enqueue("message.sent", message.Id, message.ConversationId, participants.ListingId, Actor, recipient, ct);
        db.ChatMessages.Add(message);
        db.Record("message.sent", message.Id, Actor);
        await db.SaveChangesAsync(ct);
        return StatusCode(StatusCodes.Status201Created, new
        {
            message.Id,
            message.SenderId,
            message.Text,
            message.CreatedAt,
            hasImage = message.ContentType is not null
        });
    }

    private static bool ValidPage(int page, int pageSize) => page is >= 1 and <= 100000 && pageSize is >= 1 and <= 100;
}

public sealed record StartConversation(Guid ListingId);
public sealed record SendChatMessage(
    [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(4000)] string Text);
