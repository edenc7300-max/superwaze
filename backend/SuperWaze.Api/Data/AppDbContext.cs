using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Data;

public sealed class AppDbContext : IdentityDbContext<AppUser, Microsoft.AspNetCore.Identity.IdentityRole<int>, int>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // ── Reference tables ──────────────────────────────────────
    public DbSet<VehicleTypeInfo> VehicleTypes  => Set<VehicleTypeInfo>();
    public DbSet<ZoneCatalog>     ZoneCatalogs  => Set<ZoneCatalog>();

    // ── Store metadata ────────────────────────────────────────
    public DbSet<StoreChain>  StoreChains  => Set<StoreChain>();
    public DbSet<StoreFormat> StoreFormats => Set<StoreFormat>();
    public DbSet<Store>       Stores       => Set<Store>();

    // ── Product catalog ───────────────────────────────────────
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product>  Products   => Set<Product>();

    // ── Pricing ───────────────────────────────────────────────
    public DbSet<StorePriceLatest> StorePricesLatest => Set<StorePriceLatest>();

    // ── Shopping lists ────────────────────────────────────────
    public DbSet<ShoppingList>     ShoppingLists     => Set<ShoppingList>();
    public DbSet<ShoppingListItem> ShoppingListItems => Set<ShoppingListItem>();

    // ── Navigation ────────────────────────────────────────────
    public DbSet<StoreZone> StoreZones => Set<StoreZone>();

    // ── Queue ─────────────────────────────────────────────────
    public DbSet<QueueReport>   QueueReports    => Set<QueueReport>();
    // Merged table replacing store_hourly_stats + store_queue_state
    public DbSet<StoreQueueStat> StoreQueueStats => Set<StoreQueueStat>();

    // ── Promotions ────────────────────────────────────────────
    public DbSet<Promotion> Promotions => Set<Promotion>();

    // ── Stochastic Model (V008) ───────────────────────────────
    public DbSet<UserStoreVisit> UserStoreVisits => Set<UserStoreVisit>();
    public DbSet<CheckoutEvent>  CheckoutEvents  => Set<CheckoutEvent>();
    public DbSet<CheckoutLane>   CheckoutLanes   => Set<CheckoutLane>();

    // ── Auth ──────────────────────────────────────────────────
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    // ── User Clubs (personalized discounts — V014) ────────────
    public DbSet<UserClub> UserClubs => Set<UserClub>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        // ── Reference tables ──────────────────────────────────
        b.Entity<VehicleTypeInfo>().ToTable("vehicle_types").HasKey(x => x.VehicleTypeId);
        b.Entity<ZoneCatalog>().ToTable("zone_catalog").HasKey(x => x.ZoneCode);

        // ── Store metadata ────────────────────────────────────
        b.Entity<StoreChain>().ToTable("store_chains").HasKey(x => x.ChainId);
        b.Entity<StoreFormat>().ToTable("store_formats").HasKey(x => x.FormatId);
        b.Entity<Store>().ToTable("stores").HasKey(x => x.StoreId);

        // ── Product catalog ───────────────────────────────────
        b.Entity<Category>().ToTable("categories").HasKey(x => x.CategoryId);
        b.Entity<Product>().ToTable("products").HasKey(x => x.ProductId);

        // ── Pricing ───────────────────────────────────────────
        b.Entity<StorePriceLatest>()
            .ToTable("store_prices_latest")
            .HasKey(x => new { x.StoreId, x.ProductId });

        // ── Shopping lists ────────────────────────────────────
        b.Entity<ShoppingList>().ToTable("shopping_lists").HasKey(x => x.ListId);
        b.Entity<ShoppingListItem>().ToTable("shopping_list_items").HasKey(x => x.ItemId);
        b.Entity<ShoppingListItem>()
            .HasIndex(x => new { x.ListId, x.ProductId })
            .IsUnique();

        // ── Navigation ────────────────────────────────────────
        b.Entity<StoreZone>()
            .ToTable("store_zones")
            .HasKey(x => new { x.StoreId, x.ZoneCode });

        // ── Queue ─────────────────────────────────────────────
        b.Entity<QueueReport>().ToTable("queue_reports").HasKey(x => x.ReportId);

        // Merged table (replaces store_hourly_stats + store_queue_state)
        b.Entity<StoreQueueStat>()
            .ToTable("store_queue_stats")
            .HasKey(x => new { x.StoreId, x.DayOfWeek, x.HourOfDay });

        // ── Promotions ────────────────────────────────────────
        b.Entity<Promotion>().ToTable("promotions").HasKey(x => x.PromoId);

        // ── Stochastic Model (V008) ───────────────────────────
        b.Entity<UserStoreVisit>().ToTable("user_store_visits").HasKey(x => x.VisitId);
        b.Entity<CheckoutEvent>().ToTable("checkout_events").HasKey(x => x.EventId);
        b.Entity<CheckoutLane>().ToTable("checkout_lanes").HasKey(x => x.LaneId);
        b.Entity<Promotion>().Property(x => x.DiscountPct).HasColumnType("numeric(5,2)");
        b.Entity<Promotion>().Property(x => x.DiscountedPrice).HasColumnType("numeric(10,2)");

        // ── Auth ──────────────────────────────────────────────
        b.Entity<RefreshToken>().ToTable("refresh_tokens");
        b.Entity<RefreshToken>()
            .HasIndex(x => new { x.UserId, x.TokenHash })
            .IsUnique();

        // ── User Clubs ────────────────────────────────────────
        b.Entity<UserClub>().ToTable("user_clubs").HasKey(x => x.ClubId);
        b.Entity<UserClub>().Property(x => x.DiscountPct).HasColumnType("numeric(5,2)");
        b.Entity<UserClub>().Property(x => x.DiscountFixed).HasColumnType("numeric(10,2)");
        b.Entity<UserClub>().Property(x => x.MinBasketAmount).HasColumnType("numeric(10,2)");

        // AppUser → VehicleTypes FK
        b.Entity<AppUser>()
            .HasOne<VehicleTypeInfo>()
            .WithMany()
            .HasForeignKey(u => u.VehicleTypeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
