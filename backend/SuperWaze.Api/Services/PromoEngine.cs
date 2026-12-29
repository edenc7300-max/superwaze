using SuperWaze.Api.Domain;

namespace SuperWaze.Api.Services;

/// <summary>
/// מנוע המבצעים של SuperWaze — תומך ב-Stacking (כפל מבצעים).
///
/// אלגוריתם הפעלה לכל מוצר:
///   שלב א': EXCLUSIVE — בחר המבצע הבלעדי עם החיסכון הגדול ביותר → מחיר ביניים.
///   שלב ב': ADDITIVE  — הפעל כל מבצעי ADDITIVE על גבי מחיר הביניים (לפי הסדר).
///
/// סוגי מבצע: PRICE_CUT | PCT_OFF | MULTI_BUY | BUY_GET | OTHER
/// </summary>
public sealed class PromoEngine
{
    // ── Public API ────────────────────────────────────────────

    /// <summary>
    /// מחשב עלות + חיסכון לפריט בודד, עם תמיכה מלאה ב-Stacking.
    /// </summary>
    public static PromoResult Apply(
        decimal regularPrice,
        double  quantity,
        IReadOnlyList<Promotion> promos,
        bool isMember = false)
    {
        decimal qty = (decimal)quantity;
        if (qty <= 0 || promos.Count == 0)
            return NoSavings(regularPrice, qty);

        var eligible = promos
            .Where(p => !p.IsMemberOnly || isMember)
            .ToList();

        if (eligible.Count == 0)
            return NoSavings(regularPrice, qty);

        // ── שלב א': EXCLUSIVE ────────────────────────────────
        var exclusives = eligible
            .Where(p => p.StackingMode.Equals("EXCLUSIVE", StringComparison.OrdinalIgnoreCase))
            .ToList();

        PromoResult? bestExclusive = null;

        foreach (var p in exclusives)
        {
            var r = CalcSingle(regularPrice, qty, p);
            if (bestExclusive is null || r.Savings > bestExclusive.Savings)
                bestExclusive = r;
        }

        // מחיר ביניים ליחידה
        decimal midUnitPrice = (bestExclusive is not null && bestExclusive.Savings > 0)
            ? bestExclusive.FinalCost / qty
            : regularPrice;

        // ── שלב ב': ADDITIVE — מוחל על גבי מחיר הביניים ────
        var additives = eligible
            .Where(p => p.StackingMode.Equals("ADDITIVE", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.DiscountPct ?? 0)
            .ToList();

        decimal currentUnit   = midUnitPrice;
        var appliedAdditives  = new List<Promotion>();

        foreach (var p in additives)
        {
            if (p.PromoType == "PCT_OFF" && p.DiscountPct is > 0 and < 100)
            {
                currentUnit = decimal.Round(currentUnit * (1m - p.DiscountPct.Value / 100m), 4);
                appliedAdditives.Add(p);
            }
            else if (p.PromoType == "PRICE_CUT"
                     && p.DiscountedPrice.HasValue
                     && p.DiscountedPrice.Value < currentUnit)
            {
                currentUnit = p.DiscountedPrice.Value;
                appliedAdditives.Add(p);
            }
        }

        decimal finalCost    = decimal.Round(currentUnit * qty, 2);
        decimal totalSavings = decimal.Round(regularPrice * qty - finalCost, 2);

        if (totalSavings <= 0)
            return NoSavings(regularPrice, qty);

        return new PromoResult(
            finalCost,
            totalSavings,
            bestExclusive?.AppliedPromo,
            appliedAdditives);
    }

    /// <summary>
    /// מחשב מחיר סל מלא עם מבצעים + stacking.
    /// </summary>
    public static BasketPromoResult ApplyToBasket(
        IReadOnlyList<BasketItem> items,
        IReadOnlyDictionary<int, IReadOnlyList<Promotion>> promosByProduct,
        bool isMember = false)
    {
        decimal totalFinal   = 0m;
        decimal totalSavings = 0m;
        var details = new List<ItemPromoDetail>(items.Count);

        foreach (var item in items)
        {
            promosByProduct.TryGetValue(item.ProductId, out var promos);
            var result = Apply(item.RegularPrice, item.Quantity, promos ?? [], isMember);

            totalFinal   += result.FinalCost;
            totalSavings += result.Savings;

            if (result.Savings > 0)
                details.Add(new ItemPromoDetail(
                    item.ProductId,
                    item.ProductName,
                    result.Savings,
                    BuildDescription(result)));
        }

        return new BasketPromoResult(
            decimal.Round(totalFinal,   2),
            decimal.Round(totalSavings, 2),
            details);
    }

    // ── חישוב מבצע בודד (ללא stacking) ──────────────────────

    private static PromoResult CalcSingle(decimal regularPrice, decimal qty, Promotion p)
        => p.PromoType switch
        {
            "PRICE_CUT" => CalcPriceCut(regularPrice, qty, p),
            "PCT_OFF"   => CalcPctOff(regularPrice, qty, p),
            "MULTI_BUY" => CalcMultiBuy(regularPrice, qty, p),
            "BUY_GET"   => CalcBuyGet(regularPrice, qty, p),
            _           => NoSavings(regularPrice, qty)
        };

    private static PromoResult CalcPriceCut(decimal regularPrice, decimal qty, Promotion p)
    {
        if (p.DiscountedPrice is null || p.DiscountedPrice >= regularPrice)
            return NoSavings(regularPrice, qty);
        decimal final   = decimal.Round(p.DiscountedPrice.Value * qty, 2);
        decimal savings = decimal.Round((regularPrice - p.DiscountedPrice.Value) * qty, 2);
        return new PromoResult(final, savings, p, []);
    }

    private static PromoResult CalcPctOff(decimal regularPrice, decimal qty, Promotion p)
    {
        if (p.DiscountPct is null or <= 0 or >= 100)
            return NoSavings(regularPrice, qty);
        decimal promo   = decimal.Round(regularPrice * (1m - p.DiscountPct.Value / 100m), 2);
        decimal final   = decimal.Round(promo * qty, 2);
        decimal savings = decimal.Round(regularPrice * qty - final, 2);
        return new PromoResult(final, savings, p, []);
    }

    private static PromoResult CalcMultiBuy(decimal regularPrice, decimal qty, Promotion p)
    {
        if (p.DiscountedPrice is null || p.MinQty < 2)
            return NoSavings(regularPrice, qty);
        decimal bundles   = Math.Floor(qty / p.MinQty);
        decimal remainder = qty - bundles * p.MinQty;
        decimal final     = decimal.Round(bundles * p.DiscountedPrice.Value + remainder * regularPrice, 2);
        decimal savings   = Math.Max(0m, decimal.Round(regularPrice * qty - final, 2));
        if (savings <= 0) return NoSavings(regularPrice, qty);
        return new PromoResult(final, savings, p, []);
    }

    private static PromoResult CalcBuyGet(decimal regularPrice, decimal qty, Promotion p)
    {
        if (p.RewardQty is null or <= 0 || p.MinQty < 1)
            return NoSavings(regularPrice, qty);
        decimal groupSize = p.MinQty + p.RewardQty.Value;
        decimal groups    = Math.Floor(qty / groupSize);
        decimal remainder = qty - groups * groupSize;
        decimal paid      = groups * p.MinQty + Math.Min(remainder, p.MinQty);
        decimal savings   = decimal.Round((qty - paid) * regularPrice, 2);
        if (savings <= 0) return NoSavings(regularPrice, qty);
        return new PromoResult(decimal.Round(paid * regularPrice, 2), savings, p, []);
    }

    private static PromoResult NoSavings(decimal price, decimal qty)
        => new(decimal.Round(price * qty, 2), 0m, null, []);

    private static string BuildDescription(PromoResult r)
    {
        var parts = new List<string>();
        if (r.AppliedPromo is not null)
            parts.Add(r.AppliedPromo.Description ?? r.AppliedPromo.PromoType);
        foreach (var a in r.AppliedAdditives)
            parts.Add(a.Description ?? $"+{a.DiscountPct}% הנחת מועדון");
        return string.Join(" | ", parts);
    }
}

// ── Result types ─────────────────────────────────────────────

public sealed record PromoResult(
    decimal FinalCost,
    decimal Savings,
    Promotion? AppliedPromo,
    IReadOnlyList<Promotion> AppliedAdditives);

public sealed record BasketItem(
    int     ProductId,
    string  ProductName,
    decimal RegularPrice,
    double  Quantity);

public sealed record BasketPromoResult(
    decimal FinalCost,
    decimal TotalSavings,
    IReadOnlyList<ItemPromoDetail> Details);

public sealed record ItemPromoDetail(
    int     ProductId,
    string  ProductName,
    decimal Savings,
    string  PromoDescription);
