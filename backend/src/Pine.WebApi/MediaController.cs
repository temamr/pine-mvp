using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
namespace Pine.WebApi;

[ApiController, Route("api")]
public sealed class MediaController(PineDb db, IConfiguration config) : ControllerBase
{
    private string Root => Path.GetFullPath(config["Media:Root"] ?? "media");
    [Authorize, HttpPost("listings/{id:guid}/images"), RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Upload(Guid id, IFormFile file, CancellationToken ct)
    {
        if (!config.GetValue("Features:MediaUploads", true)) return StatusCode(503);
        var listing = await db.Listings.FindAsync([id], ct);
        if (listing is null) return NotFound();
        var actor = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if (listing.SellerId != actor) return Forbid();
        if (listing.Status is "reserved" or "sold") return Conflict();
        if (file.Length is < 12 or > 5 * 1024 * 1024) return BadRequest();
        await using var input = file.OpenReadStream();
        var bytes = new byte[12]; await input.ReadExactlyAsync(bytes, ct);
        var type = ImageType(bytes);
        if (type is null || file.ContentType != type) return BadRequest();
        if (await db.Media.CountAsync(x => x.ListingId == id, ct) >= 10) return Conflict();
        var media = new Media { OwnerId = actor, ListingId = id, ContentType = type, FileName = Guid.NewGuid().ToString("N"), Position = await db.Media.CountAsync(x => x.ListingId == id, ct) };
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, media.FileName);
        try
        {
            await using (var output = System.IO.File.Create(path)) { await output.WriteAsync(bytes, ct); await input.CopyToAsync(output, ct); }
            db.Media.Add(media); listing.Status = "draft"; listing.UpdatedAt = DateTimeOffset.UtcNow;
            db.Record("media.uploaded", media.Id, actor); await db.SaveChangesAsync(ct);
        }
        catch { System.IO.File.Delete(path); throw; }
        return Created($"/api/media/{media.Id}", new { media.Id, url = $"/api/media/{media.Id}" });
    }
    [HttpGet("media/{id:guid}")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var media = await db.Media.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (media is null) return NotFound();
        var listing = await db.Listings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == media.ListingId, ct);
        var actor = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var value) ? value : (Guid?)null;
        if (listing is null || !ListingRules.CanRead(listing, actor)) return NotFound();
        var path = Path.Combine(Root, media.FileName);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return System.IO.File.Exists(path) ? PhysicalFile(path, media.ContentType) : NotFound();
    }
    public static string? ImageType(byte[] header)
    {
        if (header.Length < 12) return null;
        if (header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "image/png";
        if (header[0] == 255 && header[1] == 216 && header[2] == 255) return "image/jpeg";
        if (System.Text.Encoding.ASCII.GetString(header, 0, 4) == "RIFF" && System.Text.Encoding.ASCII.GetString(header, 8, 4) == "WEBP") return "image/webp";
        return null;
    }
}
