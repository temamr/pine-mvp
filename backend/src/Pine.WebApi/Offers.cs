using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Pine.WebApi;

public sealed class Offer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid SenderId { get; set; }
    public Guid? PreviousOfferId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Status { get; set; } = "open";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Deal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ListingId { get; set; }
    public Guid OfferId { get; set; }
    public Guid BuyerId { get; set; }
    public Guid SellerId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "";
    public string Status { get; set; } = "reserved";
}

public sealed record PriceRequest(
    [Range(typeof(decimal), "0.01", "100000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    decimal Amount);

[ApiController, Authorize, Route("api/conversations/{conversationId:guid}/offers")]
public sealed class OffersController(PineDb db, MarketplaceOutbox outbox) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> List(Guid conversationId, CancellationToken ct, int page = 1, int pageSize = 20)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100) return BadRequest();
        if (await ConversationForActor(conversationId, ct) is null) return NotFound();
        return Ok(await db.Offers.AsNoTracking().Where(o => o.ConversationId == conversationId)
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct));
    }

    [HttpPost]
    public Task<IActionResult> Propose(Guid conversationId, PriceRequest input, CancellationToken ct) =>
        Create(conversationId, null, input, ct);

    [HttpPost("{offerId:guid}/counter")]
    public Task<IActionResult> Counter(Guid conversationId, Guid offerId, PriceRequest input, CancellationToken ct) =>
        Create(conversationId, offerId, input, ct);

    [HttpPost("{offerId:guid}/accept")]
    public Task<IActionResult> Accept(Guid conversationId, Guid offerId, CancellationToken ct) =>
        Resolve(conversationId, offerId, true, ct);

    [HttpPost("{offerId:guid}/decline")]
    public Task<IActionResult> Decline(Guid conversationId, Guid offerId, CancellationToken ct) =>
        Resolve(conversationId, offerId, false, ct);

    private async Task<IActionResult> Create(Guid conversationId, Guid? previousId, PriceRequest input, CancellationToken ct)
    {
        if (decimal.Round(input.Amount, 2) != input.Amount) return BadRequest();
        var conversation = await ConversationForActor(conversationId, ct);
        if (conversation is null) return NotFound();
        if (previousId is null && conversation.BuyerId != Actor) return Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var listing = await LockListing(conversation.ListingId, ct);
        if (listing?.Status != "published") return Conflict();

        var open = await db.Offers.SingleOrDefaultAsync(o => o.ConversationId == conversationId && o.Status == "open", ct);
        if (previousId.HasValue)
        {
            if (open?.Id != previousId) return Conflict();
            if (open!.SenderId == Actor) return Forbid();
            open.Status = "countered";
            await db.SaveChangesAsync(ct);
        }
        else if (open is not null)
        {
            return Conflict();
        }

        var offer = new Offer
        {
            ConversationId = conversationId,
            SenderId = Actor,
            PreviousOfferId = previousId,
            Amount = input.Amount,
            Currency = listing.Currency
        };
        db.Offers.Add(offer);
        var eventType = previousId.HasValue ? "offer.countered" : "offer.created";
        var recipient = conversation.BuyerId == Actor ? conversation.SellerId : conversation.BuyerId;
        db.Record(eventType, offer.Id, Actor);
        await outbox.Enqueue(eventType, offer.Id, conversationId, listing.Id, Actor, recipient, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return StatusCode(StatusCodes.Status201Created, offer);
    }

    private async Task<IActionResult> Resolve(Guid conversationId, Guid offerId, bool accept, CancellationToken ct)
    {
        var conversation = await ConversationForActor(conversationId, ct);
        if (conversation is null) return NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var listing = await LockListing(conversation.ListingId, ct);
        var offer = await db.Offers.SingleOrDefaultAsync(o => o.Id == offerId && o.ConversationId == conversationId, ct);
        if (offer is null) return NotFound();
        if (offer.SenderId == Actor) return Forbid();
        var status = accept ? "accepted" : "declined";
        if (offer.Status == status) return await Resolution(offer, ct);
        if (offer.Status != "open" || listing?.Status != "published") return Conflict();

        offer.Status = status;
        if (accept)
        {
            var deal = new Deal
            {
                ListingId = listing.Id,
                OfferId = offer.Id,
                BuyerId = conversation.BuyerId,
                SellerId = conversation.SellerId,
                Amount = offer.Amount,
                Currency = offer.Currency
            };
            db.Deals.Add(deal);
            db.Record("deal.reserved", deal.Id, Actor);
            await outbox.Enqueue("deal.reserved", deal.Id, conversationId, listing.Id, Actor, offer.SenderId, ct);
            listing.Status = "reserved";
            listing.UpdatedAt = DateTimeOffset.UtcNow;
            await db.Offers.Where(o => o.Id != offerId && o.Status == "open"
                && db.Conversations.Any(c => c.Id == o.ConversationId && c.ListingId == listing.Id))
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.Status, "declined"), ct);
        }
        var eventType = accept ? "offer.accepted" : "offer.declined";
        db.Record(eventType, offer.Id, Actor);
        await outbox.Enqueue(eventType, offer.Id, conversationId, listing.Id, Actor, offer.SenderId, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await Resolution(offer, ct);
    }

    private async Task<IActionResult> Resolution(Offer offer, CancellationToken ct)
    {
        var deal = offer.Status == "accepted"
            ? await db.Deals.AsNoTracking().SingleAsync(d => d.OfferId == offer.Id, ct)
            : null;
        return Ok(new { offer, deal });
    }

    private Task<Conversation?> ConversationForActor(Guid id, CancellationToken ct) =>
        db.Conversations.AsNoTracking().SingleOrDefaultAsync(
            c => c.Id == id && (c.BuyerId == Actor || c.SellerId == Actor), ct);

    private async Task<Listing?> LockListing(Guid id, CancellationToken ct)
    {
        var rows = await db.Listings.FromSqlInterpolated($"""SELECT * FROM "Listings" WHERE "Id" = {id} FOR UPDATE""")
            .ToListAsync(ct);
        return rows.SingleOrDefault();
    }
}
