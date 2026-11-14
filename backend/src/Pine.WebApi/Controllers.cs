using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace Pine.WebApi;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(PineDb db, IPasswordHasher<User> hasher, TokenService tokens) : ControllerBase
{
    [HttpPost("register")]
    public async Task<IActionResult> Register(RegisterRequest input, CancellationToken ct)
    {
        var email = input.Email.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(input.DisplayName) || input.DisplayName.Trim().Length < 2) return BadRequest();
        if (await db.Users.AnyAsync(x => x.Email == email, ct)) return Conflict();
        var user = new User { Email = email, DisplayName = input.DisplayName.Trim() };
        user.PasswordHash = hasher.HashPassword(user, input.Password);
        db.Users.Add(user); db.Record("user.registered", user.Id, user.Id);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Conflict(); }
        return Created("/api/profile", tokens.Issue(user));
    }
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest input, CancellationToken ct)
    {
        var email = input.Email.Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email, ct);
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed) return Unauthorized();
        return Ok(tokens.Issue(user));
    }
}
[ApiController, Authorize, Route("api/profile")]
public sealed class ProfileController(PineDb db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var user = await db.Users.FindAsync([Actor], ct);
        return user is null ? NotFound() : Ok(new { user.Id, user.DisplayName, user.Email, user.Role, user.CreatedAt });
    }
    [HttpPut]
    public async Task<IActionResult> Update(ProfileRequest input, CancellationToken ct)
    {
        if (input.DisplayName.Trim().Length < 2) return BadRequest();
        var user = await db.Users.FindAsync([Actor], ct);
        if (user is null) return NotFound();
        user.DisplayName = input.DisplayName.Trim(); db.Record("profile.updated", user.Id, Actor);
        await db.SaveChangesAsync(ct); return NoContent();
    }
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
[ApiController, Route("api")]
public sealed class CatalogController(PineDb db) : ControllerBase
{
    private Guid? Actor => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    [HttpGet("categories")]
    public async Task<IActionResult> Categories(CancellationToken ct) => Ok(await db.Categories.AsNoTracking().OrderBy(x => x.Name).ToListAsync(ct));
    [HttpGet("listings")]
    public async Task<IActionResult> List(CancellationToken ct, string? query = null, Guid? categoryId = null,
        decimal? minPrice = null, decimal? maxPrice = null, string? condition = null, string? location = null,
        string sort = "newest", int page = 1, int pageSize = 20, bool mine = false)
    {
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100 || minPrice < 0 || maxPrice < 0 || minPrice > maxPrice
            || query?.Length > 200 || location?.Length > 200 || (condition is not null && !ListingRules.Conditions.Contains(condition))
            || !new[] { "newest", "price_low", "price_high" }.Contains(sort)) return BadRequest();
        var q = db.Listings.AsNoTracking();
        if (mine) { if (Actor is null) return Unauthorized(); q = q.Where(x => x.SellerId == Actor); }
        else q = q.Where(x => x.Status == "published" || x.Status == "reserved");
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = SearchPattern(query);
            q = q.Where(x => EF.Functions.ILike(EF.Functions.Collate(x.Title, "pg_unicode_fast"), term, "\\")
                || EF.Functions.ILike(EF.Functions.Collate(x.Description, "pg_unicode_fast"), term, "\\"));
        }
        if (categoryId.HasValue) q = q.Where(x => x.CategoryId == categoryId);
        if (minPrice.HasValue) q = q.Where(x => x.Price >= minPrice);
        if (maxPrice.HasValue) q = q.Where(x => x.Price <= maxPrice);
        if (condition is not null) q = q.Where(x => x.Condition == condition);
        if (!string.IsNullOrWhiteSpace(location))
        {
            var term = SearchPattern(location);
            q = q.Where(x => EF.Functions.ILike(EF.Functions.Collate(x.Location, "pg_unicode_fast"), term, "\\"));
        }
        var total = await q.CountAsync(ct);
        var sorted = sort switch { "price_low" => q.OrderBy(x => x.Price).ThenBy(x => x.Id), "price_high" => q.OrderByDescending(x => x.Price).ThenBy(x => x.Id), _ => q.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id) };
        var items = await sorted.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new { items, total, page, pageSize, covers = await Covers(items, ct) });
    }
    [HttpGet("listings/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (listing is null || !ListingRules.CanRead(listing, Actor)) return NotFound();
        var seller = await db.Users.Where(u => u.Id == listing.SellerId).Select(u => new { u.DisplayName }).SingleAsync(ct);
        return Ok(new { listing, seller, images = await db.Media.Where(x => x.ListingId == id).OrderBy(x => x.Position).Select(x => new { x.Id, x.Position, url = "/api/media/" + x.Id }).ToListAsync(ct) });
    }
    [Authorize, HttpPost("listings")]
    public async Task<IActionResult> Create(ListingRequest input, CancellationToken ct)
    {
        if (!await Valid(input, ct)) return BadRequest();
        var listing = new Listing { SellerId = Actor!.Value }; ListingRules.Apply(listing, input);
        db.Listings.Add(listing); db.Record("listing.created", listing.Id, Actor.Value);
        await db.SaveChangesAsync(ct); return Created($"/api/listings/{listing.Id}", listing);
    }
    [Authorize, HttpPut("listings/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, ListingRequest input, CancellationToken ct)
    {
        var listing = await db.Listings.FindAsync([id], ct);
        if (listing is null) return NotFound();
        if (!ListingRules.CanEdit(listing, Actor!.Value)) return Forbid();
        if (listing.Status is "reserved" or "sold") return Conflict();
        if (!await Valid(input, ct)) return BadRequest();
        ListingRules.Apply(listing, input); db.Record("listing.updated", id, Actor.Value);
        await db.SaveChangesAsync(ct); return NoContent();
    }
    [Authorize, HttpPost("listings/{id:guid}/publish")]
    public async Task<IActionResult> Publish(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.FindAsync([id], ct);
        if (listing is null) return NotFound();
        if (!ListingRules.CanEdit(listing, Actor!.Value)) return Forbid();
        if (listing.Status == "published") return NoContent();
        if (listing.Status != "draft") return Conflict();
        listing.Status = "published";
        listing.UpdatedAt = DateTimeOffset.UtcNow;
        db.Record("listing.published", id, Actor.Value);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize, HttpDelete("listings/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.FindAsync([id], ct);
        if (listing is null) return NotFound();
        if (!ListingRules.CanEdit(listing, Actor!.Value)) return Forbid();
        if (listing.Status is "reserved" or "sold") return Conflict();
        db.Listings.Remove(listing); db.Record("listing.deleted", id, Actor.Value);
        await db.SaveChangesAsync(ct); return NoContent();
    }
    [Authorize, HttpGet("favorites")]
    public async Task<IActionResult> Favorites(CancellationToken ct, int page = 1, int pageSize = 20)
    {
        if (page < 1 || page > 100000 || pageSize is < 1 or > 100) return BadRequest();
        var q = from f in db.Favorites
                where f.UserId == Actor
                join l in db.Listings on f.ListingId equals l.Id
                where l.Status == "published" || l.Status == "reserved" || l.SellerId == Actor
                select l;
        var items = await q.AsNoTracking().OrderBy(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new { items, total = await q.CountAsync(ct), page, pageSize, covers = await Covers(items, ct) });
    }
    [Authorize, HttpPut("favorites/{id:guid}")]
    public async Task<IActionResult> Favorite(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.FindAsync([id], ct);
        if (listing is null || !ListingRules.CanRead(listing, Actor)) return NotFound();
        if (await db.Favorites.AnyAsync(x => x.UserId == Actor && x.ListingId == id, ct)) return NoContent();
        db.Favorites.Add(new Favorite { UserId = Actor!.Value, ListingId = id });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { }
        return NoContent();
    }
    [Authorize, HttpDelete("favorites/{id:guid}")]
    public async Task<IActionResult> Unfavorite(Guid id, CancellationToken ct)
    {
        var item = await db.Favorites.FindAsync([Actor!.Value, id], ct);
        if (item is not null) { db.Favorites.Remove(item); await db.SaveChangesAsync(ct); }
        return NoContent();
    }
    private static string SearchPattern(string value) =>
        "%" + value.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";

    private async Task<Dictionary<Guid, string>> Covers(List<Listing> items, CancellationToken ct)
    {
        var ids = items.Select(x => x.Id).ToArray();
        var covers = await db.Media.Where(m => ids.Contains(m.ListingId))
            .GroupBy(m => m.ListingId)
            .Select(g => new { Id = g.Key, Cover = g.OrderBy(m => m.Position).ThenBy(m => m.Id).Select(m => m.Id).First() })
            .ToListAsync(ct);
        return covers.ToDictionary(x => x.Id, x => $"/api/media/{x.Cover}");
    }

    private async Task<bool> Valid(ListingRequest input, CancellationToken ct) => ListingRules.Conditions.Contains(input.Condition)
        && input.Title.Trim().Length >= 8 && input.Description.Trim().Length >= 30 && input.Location.Trim().Length >= 2
        && decimal.Round(input.Price, 2) == input.Price && await db.Categories.AnyAsync(x => x.Id == input.CategoryId, ct);
}
