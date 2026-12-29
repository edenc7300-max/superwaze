using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Middleware;

namespace SuperWaze.Api.Controllers;

[ApiController]
[Route("api/shopping-list")]
[Authorize]
public sealed class ShoppingListController : ControllerBase
{
    private readonly AppDbContext _db;
    private const string DemoHebrew = "\u05d3\u05de\u05d5";

    public ShoppingListController(AppDbContext db) => _db = db;

    // ג”€ג”€ GET /api/shopping-list ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€
    // V19: ׳¨׳©׳™׳׳× ׳›׳ ׳”׳¨׳©׳™׳׳•׳× ׳©׳ ׳”׳׳©׳×׳׳©
    [HttpGet]
    public async Task<IActionResult> GetMyLists(CancellationToken ct)
    {
        var userId = GetUserId();
        var lists = await _db.ShoppingLists
            .AsNoTracking()
            .Where(l => l.UserId == userId)
            .Select(l => new {
                l.ListId,
                l.ListName,
                ItemCount = _db.ShoppingListItems.Count(i => i.ListId == l.ListId)
            })
            .ToListAsync(ct);

        return Ok(lists);
    }

    // ג”€ג”€ POST /api/shopping-list ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€
    // V19: ׳¦׳•׳¨ ׳¨׳©׳™׳׳” ׳—׳“׳©׳”
    [HttpPost]
    public async Task<IActionResult> CreateList(
        [FromBody] CreateListRequest req,
        CancellationToken ct)
    {
        var userId = GetUserId();
        var list = new ShoppingList { UserId = userId, ListName = req.Name ?? "הרשימה שלי" };
        _db.ShoppingLists.Add(list);
        await _db.SaveChangesAsync(ct);
        return Created($"/api/shopping-list/{list.ListId}", new { list.ListId, list.ListName });
    }

    // ג”€ג”€ GET /api/shopping-list/{listId}/items ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€
    // V19: ׳˜׳¢׳ ׳׳× ׳›׳ ׳”׳₪׳¨׳™׳˜׳™׳ ׳‘׳¨׳©׳™׳׳”
    [HttpGet("{listId:int}/items")]
    public async Task<IActionResult> GetItems(int listId, CancellationToken ct)
    {
        var userId = GetUserId();
        var list = await _db.ShoppingLists
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.ListId == listId && l.UserId == userId, ct);
        if (list is null) return NotFound();

        // V20 fix: EF Core cannot translate Take(1) inside left join.
        // Two-step approach: load items+products first, then batch-load prices.
        var rawItems = await (
            from si in _db.ShoppingListItems.AsNoTracking().Where(i => i.ListId == listId)
            join p in _db.Products.AsNoTracking() on si.ProductId equals p.ProductId
            join c in _db.Categories.AsNoTracking() on p.CategoryId equals c.CategoryId into cg
            from cat in cg.DefaultIfEmpty()
            select new {
                si.ItemId, si.ListId, si.ProductId,
                p.ProductName, p.Barcode, si.Quantity,
                p.Unit, CategoryName = cat != null ? cat.CategoryName : "כללי",
                si.ItemStatus, p.IsWeighted, p.Manufacturer
            }
        ).ToListAsync(ct);

        // Batch-load cheapest REAL price per product (excludes demo stores)
        var demoStoreIds = await _db.Stores.AsNoTracking()
            .Where(s => s.BranchName.Contains(DemoHebrew) || s.BranchName.Contains("Pilot"))
            .Select(s => s.StoreId)
            .ToListAsync(ct);
        var productIds = rawItems.Select(r => r.ProductId).Distinct().ToList();
        var prices = await _db.StorePricesLatest.AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId) && !demoStoreIds.Contains(p.StoreId))
            .GroupBy(p => p.ProductId)
            .Select(g => new { ProductId = g.Key, Price = g.Min(p => p.Price) })  // cheapest real price
            .ToDictionaryAsync(x => x.ProductId, x => (decimal?)x.Price, ct);

        var items = rawItems
            .Where(r => prices.ContainsKey(r.ProductId))
            .Select(r => new ShoppingListItemResponse(
                r.ItemId, r.ListId, r.ProductId, r.ProductName, r.Barcode,
                r.Quantity, r.Unit, r.CategoryName,
                prices.GetValueOrDefault(r.ProductId),
                r.ItemStatus, r.IsWeighted, r.Manufacturer
            ))
            .ToList();

        return Ok(items);
    }

    // ג”€ג”€ POST /api/shopping-list/{listId}/items ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€
    // V19: ׳”׳•׳¡׳£ ׳₪׳¨׳™׳˜ ׳׳¨׳©׳™׳׳”
    [HttpPost("{listId:int}/items")]
    public async Task<IActionResult> AddItem(
        int listId,
        [FromBody] AddItemRequest req,
        CancellationToken ct)
    {
        var userId = GetUserId();
        var list = await _db.ShoppingLists
            .FirstOrDefaultAsync(l => l.ListId == listId && l.UserId == userId, ct);
        if (list is null) return NotFound();

        // ׳‘׳“׳•׳§ ׳©׳”׳׳•׳¦׳¨ ׳§׳™׳™׳
        var product = await _db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductId == req.ProductId, ct);
        if (product is null) return BadRequest(new { error = "Product not found" });
        if (!await HasRealPriceAsync(req.ProductId, ct))
            throw new DomainValidationException("Product is not available in real stores.");

        // ׳‘׳“׳•׳§ ׳׳ ׳›׳‘׳¨ ׳‘׳¨׳©׳™׳׳” ג€” ׳׳ ׳›׳, ׳¢׳“׳›׳ ׳›׳׳•׳×
        var existing = await _db.ShoppingListItems
            .FirstOrDefaultAsync(i => i.ListId == listId && i.ProductId == req.ProductId, ct);

        if (existing is not null)
        {
            existing.Quantity += req.Quantity;
            await _db.SaveChangesAsync(ct);
            return Ok(await BuildItemResponseAsync(existing, product, ct));
        }

        var item = new ShoppingListItem
        {
            ListId    = listId,
            ProductId = req.ProductId,
            Quantity  = req.Quantity > 0 ? req.Quantity : 1,
            ItemStatus = "pending"
        };
        _db.ShoppingListItems.Add(item);
        await _db.SaveChangesAsync(ct);

        return Created($"/api/shopping-list/{listId}/items",
            await BuildItemResponseAsync(item, product, ct));
    }

    // ג”€ג”€ DELETE /api/shopping-list/{listId}/items/{itemId} ג”€ג”€ג”€ג”€
    // V19: ׳׳—׳§ ׳₪׳¨׳™׳˜ ׳׳¨׳©׳™׳׳”
    [HttpDelete("{listId:int}/items/{itemId:int}")]
    public async Task<IActionResult> RemoveItem(
        int listId, int itemId, CancellationToken ct)
    {
        var userId = GetUserId();
        var list = await _db.ShoppingLists
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.ListId == listId && l.UserId == userId, ct);
        if (list is null) return NotFound();

        var item = await _db.ShoppingListItems
            .FirstOrDefaultAsync(i => i.ItemId == itemId && i.ListId == listId, ct);
        if (item is null) return NotFound();

        _db.ShoppingListItems.Remove(item);
        await _db.SaveChangesAsync(ct);

        return NoContent();
    }

    // ג”€ג”€ DELETE /api/shopping-list/{listId}/items ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€
    // V21: ׳¨׳•׳§׳ ׳׳× ׳›׳ ׳”׳₪׳¨׳™׳˜׳™׳ ׳‘׳¨׳©׳™׳׳” (׳₪׳¢׳•׳׳× ׳׳©׳×׳׳© ׳¢׳ ׳”׳¨׳©׳™׳׳” ׳©׳׳• ׳‘׳׳‘׳“)
    [HttpDelete("{listId:int}/items")]
    public async Task<IActionResult> ClearList(int listId, CancellationToken ct)
    {
        var userId = GetUserId();
        var list = await _db.ShoppingLists
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.ListId == listId && l.UserId == userId, ct);
        if (list is null) return NotFound();

        var items = await _db.ShoppingListItems
            .Where(i => i.ListId == listId)
            .ToListAsync(ct);
        if (items.Count > 0)
        {
            _db.ShoppingListItems.RemoveRange(items);
            await _db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    // ג”€ג”€ PATCH /api/shopping-list/item/{itemId}/quantity ג”€ג”€ג”€ג”€ג”€ג”€
    // V19: ׳¢׳“׳›׳ ׳›׳׳•׳× ׳₪׳¨׳™׳˜
    [HttpPatch("item/{itemId:int}/quantity")]
    public async Task<IActionResult> UpdateQuantity(
        int itemId,
        [FromBody] UpdateQuantityRequest req,
        CancellationToken ct)
    {
        var item = await _db.ShoppingListItems.FindAsync([itemId], ct);
        if (item is null) return NotFound();

        var userId = GetUserId();
        var list = await _db.ShoppingLists
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.ListId == item.ListId && l.UserId == userId, ct);
        if (list is null) return Forbid();

        if (req.Quantity <= 0)
            return BadRequest(new { error = "Quantity must be > 0" });

        item.Quantity = req.Quantity;
        await _db.SaveChangesAsync(ct);

        var product = await _db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => p.ProductId == item.ProductId, ct);

        return Ok(await BuildItemResponseAsync(item, product, ct));
    }

    // ג”€ג”€ PATCH /api/shopping-list/item/{itemId}/status ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€
    // ׳¢׳“׳›׳ ׳¡׳˜׳˜׳•׳¡ ׳₪׳¨׳™׳˜: pending / checked / not_found
    [HttpPatch("item/{itemId:int}/status")]
    public async Task<IActionResult> UpdateItemStatus(
        int itemId,
        [FromBody] ItemStatusRequest req,
        CancellationToken ct)
    {
        if (!IsValidStatus(req.Status))
            return BadRequest(new { error = $"Invalid status: {req.Status}" });

        var item = await _db.ShoppingListItems.FindAsync([itemId], ct);
        if (item is null) return NotFound();

        // ׳•׳•׳“׳ ׳‘׳¢׳׳•׳× ג€” ׳”-list ׳©׳™׳™׳ ׳׳׳©׳×׳׳© ׳”׳׳—׳•׳‘׳¨
        var userId = GetUserId();
        var list   = await _db.ShoppingLists
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.ListId == item.ListId && l.UserId == userId, ct);
        if (list is null) return Forbid();

        item.ItemStatus = req.Status;
        await _db.SaveChangesAsync(ct);

        return Ok(new { itemId, status = req.Status });
    }

    // ג”€ג”€ POST /api/shopping-list/{listId}/heading-to-checkout ג”€ג”€
    // ׳׳©׳×׳׳© ׳׳—׳¥ "׳”׳•׳׳ ׳׳§׳•׳₪׳”"
    [HttpPost("{listId:int}/heading-to-checkout")]
    public async Task<IActionResult> MarkHeadingToCheckout(
        int listId,
        [FromBody] HeadingToCheckoutRequest req,
        CancellationToken ct)
    {
        var userId = GetUserId();

        // ׳©׳׳•׳¨ timestamp ׳‘-user_store_visits
        if (req.VisitId.HasValue)
        {
            var visit = await _db.UserStoreVisits.FindAsync([req.VisitId.Value], ct);
            // IDOR fix: verify the visit belongs to the authenticated user
            if (visit is null || visit.UserId != userId)
                return NotFound();
            if (visit.HeadingToCheckoutAt is null)
            {
                visit.HeadingToCheckoutAt = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }

        // ׳”׳—׳–׳¨ ׳׳™׳“׳¢ ׳©׳”-client ׳¦׳¨׳™׳:
        // - StandingDetector threshold ׳”׳—׳“׳© (30 ׳©׳ ׳™׳•׳×)
        // - ׳×׳—׳–׳™׳× ׳×׳•׳¨ ׳¢׳›׳©׳™׳•
        return Ok(new HeadingToCheckoutResponse(
            NewStandingThresholdSeconds: 30,
            WindowMinutes: 15,          // ׳—׳׳•׳ ׳–׳׳ ׳©׳‘׳• ׳”-threshold ׳ ׳©׳׳¨ ׳ ׳׳•׳
            Message: "בדרך לקופה! נעדכן אותך על זמן ההמתנה"
        ));
    }

    // ג”€ג”€ POST /api/shopping-list/{listId}/cancel-checkout ג”€ג”€ג”€ג”€ג”€ג”€
    // ׳׳©׳×׳׳© ׳׳—׳¥ "׳‘׳™׳˜׳•׳ ג€” ׳׳ ׳™ ׳¢׳“׳™׳™׳ ׳§׳•׳ ׳”" (Undo)
    [HttpPost("{listId:int}/cancel-checkout")]
    public async Task<IActionResult> CancelHeadingToCheckout(
        int listId,
        [FromBody] HeadingToCheckoutRequest req,
        CancellationToken ct)
    {
        var userId = GetUserId();

        if (req.VisitId.HasValue)
        {
            var visit = await _db.UserStoreVisits.FindAsync([req.VisitId.Value], ct);
            // IDOR fix: verify the visit belongs to the authenticated user
            if (visit is null || visit.UserId != userId)
                return NotFound();
            visit.HeadingToCheckoutAt = null;  // ׳‘׳˜׳
            await _db.SaveChangesAsync(ct);
        }

        return Ok(new { restored = true, thresholdSeconds = 90 });
    }

    // ג”€ג”€ GET /api/shopping-list/{listId}/summary ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€
    // ׳¡׳™׳›׳•׳ ׳׳¦׳‘ ׳”׳¨׳©׳™׳׳” ג€” ׳›׳׳” ׳ ׳¨׳›׳©, ׳›׳׳” ׳׳ ׳ ׳׳¦׳
    [HttpGet("{listId:int}/summary")]
    public async Task<IActionResult> GetSummary(int listId, CancellationToken ct)
    {
        var userId = GetUserId();
        var list   = await _db.ShoppingLists
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.ListId == listId && l.UserId == userId, ct);
        if (list is null) return NotFound();

        var items = await _db.ShoppingListItems
            .AsNoTracking()
            .Where(i => i.ListId == listId)
            .GroupBy(i => i.ItemStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int total    = items.Sum(x => x.Count);
        int checked_ = items.FirstOrDefault(x => x.Status == "checked")?.Count  ?? 0;
        int notFound = items.FirstOrDefault(x => x.Status == "not_found")?.Count ?? 0;
        int pending  = items.FirstOrDefault(x => x.Status == "pending")?.Count   ?? 0;

        return Ok(new ListSummaryResponse(total, checked_, notFound, pending));
    }

    // ג”€ג”€ Helpers ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€

    private static bool IsValidStatus(string s)
        => s is "pending" or "checked" or "not_found";

    private int GetUserId()
    {
        var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(claim, out var id) ? id : 0;
    }

    // V20: Helper to build full item response with category + price
    private async Task<ShoppingListItemResponse> BuildItemResponseAsync(
        ShoppingListItem si, Product? product, CancellationToken ct)
    {
        string catName = "כללי";
        if (product?.CategoryId.HasValue == true)
        {
            var cat = await _db.Categories.AsNoTracking()
                .FirstOrDefaultAsync(c => c.CategoryId == product.CategoryId.Value, ct);
            if (cat is not null) catName = cat.CategoryName;
        }

        // cheapest REAL price (exclude demo/Pilot stores)
        decimal? price = await _db.StorePricesLatest.AsNoTracking()
            .Where(p => p.ProductId == si.ProductId
                     && !_db.Stores.Any(s => s.StoreId == p.StoreId
                            && (s.BranchName.Contains(DemoHebrew) || s.BranchName.Contains("Pilot"))))
            .OrderBy(p => p.Price)
            .Select(p => (decimal?)p.Price)
            .FirstOrDefaultAsync(ct);

        return new ShoppingListItemResponse(
            si.ItemId, si.ListId, si.ProductId,
            product?.ProductName ?? "", product?.Barcode ?? "",
            si.Quantity, product?.Unit ?? "unit", catName, price,
            si.ItemStatus, product?.IsWeighted ?? false, product?.Manufacturer);
    }

    private Task<bool> HasRealPriceAsync(int productId, CancellationToken ct)
        => _db.StorePricesLatest.AsNoTracking()
            .AnyAsync(p => p.ProductId == productId
                        && !_db.Stores.Any(s => s.StoreId == p.StoreId
                            && (s.BranchName.Contains(DemoHebrew) || s.BranchName.Contains("Pilot"))), ct);
}

// ג”€ג”€ Request / Response DTOs ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€ג”€

public sealed record ItemStatusRequest(string Status);

public sealed record HeadingToCheckoutRequest(long? VisitId);

public sealed record HeadingToCheckoutResponse(
    int    NewStandingThresholdSeconds,
    int    WindowMinutes,
    string Message);

public sealed record ListSummaryResponse(
    int Total,
    int Checked,
    int NotFound,
    int Pending);

// V19: new DTOs
public sealed record CreateListRequest(string? Name);

public sealed record AddItemRequest(int ProductId, double Quantity = 1);

public sealed record UpdateQuantityRequest(double Quantity);

public sealed record ShoppingListItemResponse(
    int      ItemId,
    int      ListId,            // V20: was missing
    int      ProductId,
    string   ProductName,
    string   Barcode,
    double   Quantity,           // V20: was int ג†’ double (weighted products need 0.5kg)
    string   Unit,               // V20: was missing ג€” from Product.Unit
    string   CategoryName,       // V20: was missing ג€” from Category.CategoryName
    decimal? Price,              // V20: was missing ג€” from StorePriceLatest (nullable)
    string   ItemStatus,
    bool     IsWeighted,
    string?  Manufacturer);

