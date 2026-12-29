using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Services;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class BasketServiceTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"basket_{Guid.NewGuid()}")
            .Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        return db;
    }

    private static IDistributedCache CreateCache()
        => new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    // ── ללא מבצעים ───────────────────────────────────────────

    [Fact]
    public async Task EmptyList_ReturnsZeroBasket()
    {
        await using var db = CreateDb();
        var svc = new BasketService(db, CreateCache());
        var result = await svc.CalcBasketAsync(1, 999);
        Assert.Equal(0m, result.BasketCost);
        Assert.Equal(0, result.Missing);
        Assert.Equal(0, result.Covered);
    }

    [Fact]
    public async Task AllItemsAvailable_ReturnsCorrectTotal()
    {
        await using var db = CreateDb();

        db.Products.AddRange(
            new Product { ProductId = 1, Barcode = "AAA", ProductName = "Prod A" },
            new Product { ProductId = 2, Barcode = "BBB", ProductName = "Prod B" }
        );
        db.ShoppingLists.Add(new ShoppingList { ListId = 10, UserId = 1, ListName = "Test" });
        db.ShoppingListItems.AddRange(
            new ShoppingListItem { ItemId = 1, ListId = 10, ProductId = 1, Quantity = 2 },
            new ShoppingListItem { ItemId = 2, ListId = 10, ProductId = 2, Quantity = 1 }
        );
        db.StorePricesLatest.AddRange(
            new StorePriceLatest { StoreId = 5, ProductId = 1, Price = 10.00m, UpdatedAt = DateTimeOffset.UtcNow },
            new StorePriceLatest { StoreId = 5, ProductId = 2, Price = 5.50m,  UpdatedAt = DateTimeOffset.UtcNow }
        );
        await db.SaveChangesAsync();

        var result = await new BasketService(db, CreateCache()).CalcBasketAsync(5, 10);
        Assert.Equal(25.50m, result.BasketCost); // 2*10.00 + 1*5.50 (ללא מבצעים)
        Assert.Equal(0m,     result.Savings);
        Assert.Equal(0,      result.Missing);
        Assert.Equal(2,      result.Covered);
    }

    [Fact]
    public async Task SomeItemsMissing_CountsCorrectly()
    {
        await using var db = CreateDb();

        db.Products.AddRange(
            new Product { ProductId = 1, Barcode = "AAA", ProductName = "Prod A" },
            new Product { ProductId = 2, Barcode = "BBB", ProductName = "Prod B" }
        );
        db.ShoppingLists.Add(new ShoppingList { ListId = 10, UserId = 1, ListName = "Test" });
        db.ShoppingListItems.AddRange(
            new ShoppingListItem { ItemId = 1, ListId = 10, ProductId = 1, Quantity = 1 },
            new ShoppingListItem { ItemId = 2, ListId = 10, ProductId = 2, Quantity = 1 }
        );
        db.StorePricesLatest.Add(
            new StorePriceLatest { StoreId = 5, ProductId = 1, Price = 8.00m, UpdatedAt = DateTimeOffset.UtcNow }
        );
        await db.SaveChangesAsync();

        var result = await new BasketService(db, CreateCache()).CalcBasketAsync(5, 10);
        Assert.Equal(8.00m, result.BasketCost);
        Assert.Equal(1, result.Missing);
        Assert.Equal(1, result.Covered);
    }

    [Fact]
    public async Task CachingReturnsSameResult()
    {
        await using var db = CreateDb();
        var cache = CreateCache();

        db.Products.Add(new Product { ProductId = 1, Barcode = "AAA", ProductName = "Prod A" });
        db.ShoppingLists.Add(new ShoppingList { ListId = 10, UserId = 1, ListName = "Test" });
        db.ShoppingListItems.Add(new ShoppingListItem { ItemId = 1, ListId = 10, ProductId = 1, Quantity = 1 });
        db.StorePricesLatest.Add(new StorePriceLatest { StoreId = 5, ProductId = 1, Price = 3.99m, UpdatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var svc    = new BasketService(db, cache);
        var first  = await svc.CalcBasketAsync(5, 10);
        // שנה מחיר בDB — אמור לקבל תוצאה מהקאש
        db.StorePricesLatest.Single().Price = 99.99m;
        await db.SaveChangesAsync();
        var second = await svc.CalcBasketAsync(5, 10);

        Assert.Equal(first.BasketCost, second.BasketCost);
    }

    // ── עם מבצעים ─────────────────────────────────────────────

    [Fact]
    public async Task WithPriceCutPromo_AppliesDiscount()
    {
        await using var db = CreateDb();

        db.Products.Add(new Product { ProductId = 1, Barcode = "AAA", ProductName = "חלב" });
        db.ShoppingLists.Add(new ShoppingList { ListId = 10, UserId = 1, ListName = "Test" });
        db.ShoppingListItems.Add(new ShoppingListItem { ItemId = 1, ListId = 10, ProductId = 1, Quantity = 2 });
        db.StorePricesLatest.Add(new StorePriceLatest { StoreId = 5, ProductId = 1, Price = 10.00m, UpdatedAt = DateTimeOffset.UtcNow });

        // מבצע: מחיר מבצע 7.50 ≡ חיסכון 2.50×2=5
        db.Promotions.Add(new Promotion
        {
            StoreId = 5, ProductId = 1, PromoType = "PRICE_CUT",
            DiscountedPrice = 7.50m, MinQty = 1, IsActive = true,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            EndDate   = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
        });
        await db.SaveChangesAsync();

        var result = await new BasketService(db, CreateCache()).CalcBasketAsync(5, 10);
        Assert.Equal(15.00m, result.BasketCost);  // 2 × 7.50
        Assert.Equal(5.00m,  result.Savings);
        Assert.Single(result.PromoDetails);
    }

    [Fact]
    public async Task WithBuyGetPromo_Buy2Get1_CorrectSavings()
    {
        await using var db = CreateDb();

        db.Products.Add(new Product { ProductId = 1, Barcode = "AAA", ProductName = "שמפו" });
        db.ShoppingLists.Add(new ShoppingList { ListId = 10, UserId = 1, ListName = "Test" });
        // קנה 3 יחידות
        db.ShoppingListItems.Add(new ShoppingListItem { ItemId = 1, ListId = 10, ProductId = 1, Quantity = 3 });
        db.StorePricesLatest.Add(new StorePriceLatest { StoreId = 5, ProductId = 1, Price = 20.00m, UpdatedAt = DateTimeOffset.UtcNow });

        // קנה 2 קבל 1 חינם
        db.Promotions.Add(new Promotion
        {
            StoreId = 5, ProductId = 1, PromoType = "BUY_GET",
            MinQty = 2, RewardQty = 1, IsActive = true,
        });
        await db.SaveChangesAsync();

        var result = await new BasketService(db, CreateCache()).CalcBasketAsync(5, 10);
        Assert.Equal(40.00m, result.BasketCost);  // משלמים על 2 מתוך 3
        Assert.Equal(20.00m, result.Savings);
    }

    [Fact]
    public async Task ExpiredPromo_NotApplied()
    {
        await using var db = CreateDb();

        db.Products.Add(new Product { ProductId = 1, Barcode = "AAA", ProductName = "Prod" });
        db.ShoppingLists.Add(new ShoppingList { ListId = 10, UserId = 1, ListName = "Test" });
        db.ShoppingListItems.Add(new ShoppingListItem { ItemId = 1, ListId = 10, ProductId = 1, Quantity = 1 });
        db.StorePricesLatest.Add(new StorePriceLatest { StoreId = 5, ProductId = 1, Price = 10.00m, UpdatedAt = DateTimeOffset.UtcNow });

        // מבצע שפג תוקפו
        db.Promotions.Add(new Promotion
        {
            StoreId = 5, ProductId = 1, PromoType = "PRICE_CUT",
            DiscountedPrice = 5m, MinQty = 1, IsActive = true,
            EndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)), // אתמול
        });
        await db.SaveChangesAsync();

        var result = await new BasketService(db, CreateCache()).CalcBasketAsync(5, 10);
        Assert.Equal(10.00m, result.BasketCost);
        Assert.Equal(0m, result.Savings);
    }
}
