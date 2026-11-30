using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Diagnostics.HealthChecks;
namespace Pine.WebApi;

public sealed class PineDb(DbContextOptions<PineDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Listing> Listings => Set<Listing>();
    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<Media> Media => Set<Media>();
    public DbSet<Pine.Shared.Notification> Notifications => Set<Pine.Shared.Notification>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<EventLog> Events => Set<EventLog>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<HiddenConversation> HiddenConversations => Set<HiddenConversation>();
    public DbSet<Deal> Deals => Set<Deal>();
    public DbSet<Offer> Offers => Set<Offer>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.AddTransactionalOutboxEntities();
        b.Entity<User>().HasIndex(x => x.Email).IsUnique();
        b.Entity<User>().Property(x => x.Email).HasMaxLength(254);
        b.Entity<User>().Property(x => x.DisplayName).HasMaxLength(60);
        b.Entity<Category>().HasIndex(x => x.Slug).IsUnique();
        b.Entity<Category>().HasData(new Category { Id = Guid.Parse("10000000-0000-0000-0000-000000000001"), Name = "Phones", Slug = "phones" },
            new Category { Id = Guid.Parse("10000000-0000-0000-0000-000000000002"), Name = "Computers", Slug = "computers" });
        b.Entity<Listing>().Property(x => x.Price).HasPrecision(12, 2);
        b.Entity<Listing>().HasIndex(x => new { x.Status, x.CreatedAt });
        b.Entity<Listing>().HasIndex(x => new { x.CategoryId, x.Price });
        b.Entity<Listing>().HasIndex(x => new { x.SellerId, x.UpdatedAt });
        b.Entity<Listing>().HasOne<User>().WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Listing>().HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Favorite>().HasKey(x => new { x.UserId, x.ListingId });
        b.Entity<Favorite>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        b.Entity<Favorite>().HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId);
        b.Entity<Media>().HasIndex(x => new { x.ListingId, x.Position });
        b.Entity<Media>().HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId);
        b.Entity<Pine.Shared.Notification>().HasIndex(x => new { x.UserId, x.CreatedAt });
        b.Entity<Pine.Shared.Notification>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        b.Entity<Job>().HasIndex(x => new { x.Status, x.NextRunAt, x.LeaseUntil });
        b.Entity<Conversation>().HasIndex(x => new { x.ListingId, x.BuyerId }).IsUnique();
        b.Entity<Conversation>().HasIndex(x => new { x.BuyerId, x.CreatedAt });
        b.Entity<Conversation>().HasIndex(x => new { x.SellerId, x.CreatedAt });
        b.Entity<Conversation>().HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId);
        b.Entity<Conversation>().HasOne<User>().WithMany().HasForeignKey(x => x.BuyerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Conversation>().HasOne<User>().WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ChatMessage>().HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId);
        b.Entity<ChatMessage>().HasOne<User>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ChatMessage>().HasIndex(x => new { x.ConversationId, x.CreatedAt, x.Id });
        b.Entity<ChatMessage>().Property(x => x.Text).HasMaxLength(4000);
        b.Entity<HiddenConversation>().HasKey(x => new { x.ConversationId, x.UserId });
        b.Entity<HiddenConversation>().HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId);
        b.Entity<HiddenConversation>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        b.Entity<Listing>().Property(x => x.Status).IsConcurrencyToken();
        b.Entity<Offer>().Property(x => x.Amount).HasPrecision(12, 2);
        b.Entity<Offer>().HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId);
        b.Entity<Offer>().HasOne<User>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Offer>().HasIndex(x => new { x.ConversationId, x.CreatedAt, x.Id });
        b.Entity<Offer>().HasIndex(x => x.ConversationId).IsUnique().HasFilter("\"Status\" = 'open'");
        b.Entity<Deal>().HasIndex(x => x.ListingId).IsUnique();
        b.Entity<Deal>().HasIndex(x => x.OfferId).IsUnique();
        b.Entity<Deal>().Property(x => x.Amount).HasPrecision(12, 2);
        b.Entity<Deal>().HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Deal>().HasOne<Offer>().WithMany().HasForeignKey(x => x.OfferId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<EventLog>().HasIndex(x => new { x.EntityId, x.CreatedAt });
    }
    public void Record(string name, Guid entity, Guid actor) => Events.Add(new EventLog { Name = name, EntityId = entity, ActorId = actor });
}
public sealed class DbFactory : IDesignTimeDbContextFactory<PineDb>
{
    public PineDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<PineDb>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Database") ?? "Host=localhost;Database=pine;Username=pine").Options);
}
public sealed class DatabaseHealth(PineDb db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => await db.Database.CanConnectAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Database unavailable");
}
