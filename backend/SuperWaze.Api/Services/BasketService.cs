using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services;

public sealed class BasketService
{
    private readonly AppDbContext _db;
    private readonly IDistributedCache _cache;
    private static readonly Serilog.ILogger Log = Serilog.Log.ForContext<BasketService>();

    public BasketService(AppDbContext db, IDistributedCache cache) { _db = db; _cache = cache; }

    // ── CalcBasketAsync ───────────────────────────────────────
    // מחשב עלות סל עם מבצעים. מחזיר:
    //   basket        — סה"כ לתשלום אחרי מבצעים
    //   savings       — כמה חסכנו
    //   missing       — כמה מוצרים חסרים בסניף
    //   covered       — כמה מוצרים נמצאו
    //   promoDetails  — פירוט מבצעים לתצוגה
    public async Task<BasketResult> CalcBasketAsync(
        int storeId, int listId, bool isMember = false, CancellationToken ct = default)
    {
        string cacheKey = $"basket_v2:{storeId}:{listId}:{isMember}";
        var cached = await _cache.GetStringAsync(cacheKey, ct);
        if (!string.IsNullOrWhiteSpace(cached))
        {
            try
            {
                var o = JsonSerializer.Deserialize<BasketResult>(cached);
                if (o != null) return o;
            }
            catch { }
        }

        // ── 1. שלוף פריטי רשימה ──────────────────────────────
        var listItems = await _db.ShoppingListItems
            .AsNoTracking()
            .Where(i => i.ListId == listId)
            .Select(i => new { i.ProductId, i.Quantity })
            .ToListAsync(ct);

        if (listItems.Count == 0)
            return new BasketResult(0m, 0m, 0, 0, []);

        var productIds = listItems.Select(x => x.ProductId).ToArray();

        // ── 2. שלוף מחירים + שמות מוצרים בשאילתה אחת ─────────
        var priceRows = await _db.StorePricesLatest
            .AsNoTracking()
            .Where(p => p.StoreId == storeId && productIds.Contains(p.ProductId))
            .Join(_db.Products.AsNoTracking(),
                  p => p.ProductId,
                  pr => pr.ProductId,
                  (p, pr) => new { p.ProductId, p.Price, pr.ProductName })
            .ToListAsync(ct);

        var priceMap = priceRows.ToDictionary(r => r.ProductId, r => (r.Price, r.ProductName));

        // ── 3. שלוף מבצעים פעילים לסניף ─────────────────────
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var promoRows = await _db.Promotions
            .AsNoTracking()
            .Where(p => p.StoreId == storeId
                     && p.IsActive
                     && productIds.Contains(p.ProductId!.Value)
                     && (p.StartDate == null || p.StartDate <= today)
                     && (p.EndDate   == null || p.EndDate   >= today))
            .ToListAsync(ct);

        // מיין: מבצעי מועדון קודמים, ואז לפי חיסכון פוטנציאלי גדול יותר
        var promosByProduct = promoRows
            .OrderByDescending(p => p.IsMemberOnly)
            .ThenByDescending(p => p.DiscountPct ?? 0)
            .GroupBy(p => p.ProductId!.Value)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<Promotion>)g.ToList());

        // ── 4. בנה basket items ────────────────────────────────
        var basketItems  = new List<BasketItem>();
        int covered = 0, missing = 0;

        foreach (var it in listItems)
        {
            if (priceMap.TryGetValue(it.ProductId, out var p))
            {
                basketItems.Add(new BasketItem(it.ProductId, p.ProductName, p.Price, it.Quantity));
                covered++;
            }
            else missing++;
        }

        // ── 5. הפעל מנוע מבצעים ──────────────────────────────
        var promoResult = PromoEngine.ApplyToBasket(basketItems, promosByProduct, isMember);

        var result = new BasketResult(
            promoResult.FinalCost,
            promoResult.TotalSavings,
            missing,
            covered,
            promoResult.Details);

        // ── 6. שמור בקאש ─────────────────────────────────────
        try
        {
            await _cache.SetStringAsync(
                cacheKey,
                JsonSerializer.Serialize(result),
                new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15)
                },
                ct);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to cache basket result storeId={StoreId} listId={ListId}", storeId, listId);
        }

        Log.Information(
            "Basket calc storeId={StoreId} listId={ListId} total={Total} savings={Savings} covered={Covered}/{Total2}",
            storeId, listId, result.BasketCost, result.Savings, covered, listItems.Count);

        return result;
    }

    // ── Backward-compat overload (no promos) — used by RecommendationService bulk path
    // Returns only (basket, missing, covered) without promo details for speed.
    public Task<(decimal basket, int missing, int covered)> CalcBasketSimpleAsync(
        int storeId, IReadOnlyDictionary<int, decimal> priceMap,
        IReadOnlyList<(int ProductId, double Quantity)> items)
    {
        decimal total = 0m; int covered = 0, missing = 0;
        foreach (var it in items)
        {
            if (priceMap.TryGetValue(it.ProductId, out var price))
            { total += price * (decimal)it.Quantity; covered++; }
            else missing++;
        }
        return Task.FromResult((decimal.Round(total, 2), missing, covered));
    }
}

// ── Result types ─────────────────────────────────────────────

public sealed record BasketResult(
    decimal BasketCost,
    decimal Savings,
    int     Missing,
    int     Covered,
    IReadOnlyList<ItemPromoDetail> PromoDetails);
