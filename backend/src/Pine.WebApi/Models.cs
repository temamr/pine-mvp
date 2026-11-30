using System.ComponentModel.DataAnnotations;
namespace Pine.WebApi;

public sealed class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = "buyer";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
public sealed class Category
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
}
public sealed class Listing
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SellerId { get; set; }
    public Guid CategoryId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Price { get; set; }
    public string Currency { get; set; } = "AED";
    public string Condition { get; set; } = "good";
    public string Location { get; set; } = "Dubai";
    public string Status { get; set; } = "draft";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
public sealed class Favorite
{
    public Guid UserId { get; set; }
    public Guid ListingId { get; set; }
}
public sealed class Media
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerId { get; set; }
    public Guid ListingId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public int Position { get; set; }
}
public sealed class Job
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTimeOffset LastUpdated { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset NextRunAt { get; set; } = DateTimeOffset.UtcNow;
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public string? NotificationPayload { get; set; }
    public string? TraceParent { get; set; }
}
public sealed class EventLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorId { get; set; }
    public string Name { get; set; } = "";
    public Guid EntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
public sealed record RegisterRequest([Required, EmailAddress, MaxLength(254)] string Email,
    [Required, MinLength(12), MaxLength(128)] string Password,
    [Required, MinLength(2), MaxLength(60)] string DisplayName);
public sealed record LoginRequest([Required, EmailAddress, MaxLength(254)] string Email, [Required, MaxLength(128)] string Password);
public sealed record ProfileRequest([Required, MinLength(2), MaxLength(60)] string DisplayName);
public sealed record ListingRequest([Required, MinLength(8), MaxLength(90)] string Title,
    [Required, MinLength(30), MaxLength(2000)] string Description,
    [Range(typeof(decimal), "0.01", "100000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)] decimal Price, Guid CategoryId,
    [Required] string Condition, [Required, MinLength(2), MaxLength(200)] string Location);
public static class ListingRules
{
    public static readonly string[] Conditions = ["new", "like_new", "good", "fair", "for_parts"];
    public static bool CanRead(Listing listing, Guid? actor) => listing.Status is "published" or "reserved" || listing.SellerId == actor;
    public static bool CanEdit(Listing listing, Guid actor) => listing.SellerId == actor;
    public static void Apply(Listing listing, ListingRequest request)
    {
        listing.Title = request.Title.Trim(); listing.Description = request.Description.Trim();
        listing.Price = request.Price; listing.CategoryId = request.CategoryId;
        listing.Condition = request.Condition; listing.Location = request.Location.Trim();
        listing.UpdatedAt = DateTimeOffset.UtcNow;
        listing.Status = "draft";
    }
}
