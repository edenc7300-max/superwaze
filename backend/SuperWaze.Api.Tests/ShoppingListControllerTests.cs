using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Controllers;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using System.Security.Claims;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class ShoppingListControllerTests
{
    private static AppDbContext CreateDb()
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"sl_{Guid.NewGuid()}")
            .Options;
        var db = new AppDbContext(opts);
        db.Database.EnsureCreated();
        return db;
    }

    private static ShoppingListController CreateController(AppDbContext db, int userId = 1)
    {
        var ctrl = new ShoppingListController(db);
        var claims = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, userId.ToString())
        ]));
        ctrl.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claims }
        };
        return ctrl;
    }

    private static async Task<(ShoppingList list, ShoppingListItem item)> SeedAsync(
        AppDbContext db, int userId = 1)
    {
        var list = new ShoppingList { ListId = 1, UserId = userId, ListName = "Test" };
        var item = new ShoppingListItem
        {
            ItemId = 1, ListId = 1, ProductId = 100, Quantity = 1, ItemStatus = "pending"
        };
        db.ShoppingLists.Add(list);
        db.ShoppingListItems.Add(item);
        await db.SaveChangesAsync();
        return (list, item);
    }

    // ── UpdateItemStatus ──────────────────────────────────────

    [Fact]
    public async Task UpdateStatus_Checked_Saved()
    {
        await using var db = CreateDb();
        var (_, item) = await SeedAsync(db);

        var ctrl   = CreateController(db);
        var result = await ctrl.UpdateItemStatus(item.ItemId,
            new ItemStatusRequest("checked"), default);

        Assert.IsType<OkObjectResult>(result);
        var saved = await db.ShoppingListItems.FindAsync(item.ItemId);
        Assert.Equal("checked", saved!.ItemStatus);
    }

    [Fact]
    public async Task UpdateStatus_NotFound_Saved()
    {
        await using var db = CreateDb();
        var (_, item) = await SeedAsync(db);

        var ctrl   = CreateController(db);
        var result = await ctrl.UpdateItemStatus(item.ItemId,
            new ItemStatusRequest("not_found"), default);

        Assert.IsType<OkObjectResult>(result);
        var saved = await db.ShoppingListItems.FindAsync(item.ItemId);
        Assert.Equal("not_found", saved!.ItemStatus);
    }

    [Fact]
    public async Task UpdateStatus_InvalidStatus_Returns400()
    {
        await using var db = CreateDb();
        var (_, item) = await SeedAsync(db);

        var ctrl   = CreateController(db);
        var result = await ctrl.UpdateItemStatus(item.ItemId,
            new ItemStatusRequest("bought"), default);  // לא חוקי

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task UpdateStatus_WrongUser_Returns403()
    {
        await using var db = CreateDb();
        var (_, item) = await SeedAsync(db, userId: 1);

        // משתמש 2 מנסה לעדכן פריט של משתמש 1
        var ctrl   = CreateController(db, userId: 2);
        var result = await ctrl.UpdateItemStatus(item.ItemId,
            new ItemStatusRequest("checked"), default);

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task UpdateStatus_ItemNotExist_Returns404()
    {
        await using var db = CreateDb();
        await SeedAsync(db);

        var ctrl   = CreateController(db);
        var result = await ctrl.UpdateItemStatus(999,
            new ItemStatusRequest("checked"), default);

        Assert.IsType<NotFoundResult>(result);
    }

    // ── HeadingToCheckout ─────────────────────────────────────

    [Fact]
    public async Task HeadingToCheckout_SetsTimestamp()
    {
        await using var db = CreateDb();
        var visit = new UserStoreVisit
        {
            VisitId = 1, StoreId = 5, EnteredAt = DateTimeOffset.UtcNow, CartMode = false
        };
        db.UserStoreVisits.Add(visit);
        await db.SaveChangesAsync();

        var ctrl   = CreateController(db);
        var result = await ctrl.MarkHeadingToCheckout(1,
            new HeadingToCheckoutRequest(VisitId: 1), default);

        Assert.IsType<OkObjectResult>(result);
        var saved = await db.UserStoreVisits.FindAsync(1L);
        Assert.NotNull(saved!.HeadingToCheckoutAt);
    }

    [Fact]
    public async Task HeadingToCheckout_ReturnsThreshold30()
    {
        await using var db = CreateDb();
        var ctrl   = CreateController(db);
        var result = await ctrl.MarkHeadingToCheckout(1,
            new HeadingToCheckoutRequest(VisitId: null), default);

        var ok  = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<HeadingToCheckoutResponse>(ok.Value);
        Assert.Equal(30, dto.NewStandingThresholdSeconds);
    }

    [Fact]
    public async Task CancelCheckout_ClearsTimestamp()
    {
        await using var db = CreateDb();
        var visit = new UserStoreVisit
        {
            VisitId = 1, StoreId = 5,
            EnteredAt = DateTimeOffset.UtcNow,
            HeadingToCheckoutAt = DateTimeOffset.UtcNow,
            CartMode = false
        };
        db.UserStoreVisits.Add(visit);
        await db.SaveChangesAsync();

        var ctrl   = CreateController(db);
        var result = await ctrl.CancelHeadingToCheckout(1,
            new HeadingToCheckoutRequest(VisitId: 1), default);

        Assert.IsType<OkObjectResult>(result);
        var saved = await db.UserStoreVisits.FindAsync(1L);
        Assert.Null(saved!.HeadingToCheckoutAt);
    }

    // ── Summary ───────────────────────────────────────────────

    [Fact]
    public async Task GetSummary_CountsCorrectly()
    {
        await using var db = CreateDb();
        db.ShoppingLists.Add(new ShoppingList { ListId = 1, UserId = 1, ListName = "Test" });
        db.ShoppingListItems.AddRange(
            new ShoppingListItem { ItemId = 1, ListId = 1, ProductId = 1, Quantity = 1, ItemStatus = "checked" },
            new ShoppingListItem { ItemId = 2, ListId = 1, ProductId = 2, Quantity = 1, ItemStatus = "checked" },
            new ShoppingListItem { ItemId = 3, ListId = 1, ProductId = 3, Quantity = 1, ItemStatus = "not_found" },
            new ShoppingListItem { ItemId = 4, ListId = 1, ProductId = 4, Quantity = 1, ItemStatus = "pending" }
        );
        await db.SaveChangesAsync();

        var ctrl   = CreateController(db);
        var result = await ctrl.GetSummary(1, default);

        var ok  = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<ListSummaryResponse>(ok.Value);
        Assert.Equal(4, dto.Total);
        Assert.Equal(2, dto.Checked);
        Assert.Equal(1, dto.NotFound);
        Assert.Equal(1, dto.Pending);
    }

    [Fact]
    public async Task GetSummary_WrongUser_Returns404()
    {
        await using var db = CreateDb();
        db.ShoppingLists.Add(new ShoppingList { ListId = 1, UserId = 1, ListName = "Test" });
        await db.SaveChangesAsync();

        var ctrl   = CreateController(db, userId: 2);
        var result = await ctrl.GetSummary(1, default);

        Assert.IsType<NotFoundResult>(result);
    }
}
