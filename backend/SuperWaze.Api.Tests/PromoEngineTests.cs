using SuperWaze.Api.Domain;
using SuperWaze.Api.Services;
using Xunit;

namespace SuperWaze.Api.Tests;

public sealed class PromoEngineTests
{
    // ── helpers ──────────────────────────────────────────────

    private static Promotion MakePromo(
        string type,
        decimal? discountedPrice = null,
        decimal? discountPct     = null,
        int minQty               = 1,
        int? rewardQty           = null,
        bool memberOnly          = false)
        => new()
        {
            PromoId         = 1,
            StoreId         = 1,
            ProductId       = 1,
            PromoType       = type,
            MinQty          = minQty,
            DiscountedPrice = discountedPrice,
            DiscountPct     = discountPct,
            RewardQty       = rewardQty,
            IsMemberOnly    = memberOnly,
            IsActive        = true,
        };

    private static BasketItem Item(int productId = 1, string name = "חלב", decimal price = 10m, double qty = 1)
        => new(productId, name, price, qty);

    // ── PRICE_CUT ──────────────────────────────────────────────

    [Fact]
    public void PriceCut_SingleUnit_ReturnsSavings()
    {
        var promo  = MakePromo("PRICE_CUT", discountedPrice: 7.50m);
        var result = PromoEngine.Apply(10m, 1, [promo]);
        Assert.Equal(7.50m, result.FinalCost);
        Assert.Equal(2.50m, result.Savings);
        Assert.Same(promo, result.AppliedPromo);
    }

    [Fact]
    public void PriceCut_MultipleUnits_ScalesCorrectly()
    {
        var promo  = MakePromo("PRICE_CUT", discountedPrice: 6m);
        var result = PromoEngine.Apply(10m, 3, [promo]);
        Assert.Equal(18m, result.FinalCost);   // 3 × 6
        Assert.Equal(12m, result.Savings);     // 3 × (10-6)
    }

    [Fact]
    public void PriceCut_PromoHigherThanRegular_NoSavings()
    {
        var promo  = MakePromo("PRICE_CUT", discountedPrice: 15m); // גבוה ממחיר רגיל
        var result = PromoEngine.Apply(10m, 1, [promo]);
        Assert.Equal(0m, result.Savings);
        Assert.Null(result.AppliedPromo);
    }

    // ── PCT_OFF ────────────────────────────────────────────────

    [Fact]
    public void PctOff_20Percent_CorrectDiscount()
    {
        var promo  = MakePromo("PCT_OFF", discountPct: 20m);
        var result = PromoEngine.Apply(10m, 1, [promo]);
        Assert.Equal(8m, result.FinalCost);
        Assert.Equal(2m, result.Savings);
    }

    [Fact]
    public void PctOff_MultipleUnits_TotalDiscount()
    {
        var promo  = MakePromo("PCT_OFF", discountPct: 50m);
        var result = PromoEngine.Apply(10m, 4, [promo]);
        Assert.Equal(20m, result.FinalCost);   // 4 × 5
        Assert.Equal(20m, result.Savings);
    }

    [Fact]
    public void PctOff_Zero_NoSavings()
    {
        var promo  = MakePromo("PCT_OFF", discountPct: 0m);
        var result = PromoEngine.Apply(10m, 2, [promo]);
        Assert.Equal(0m, result.Savings);
    }

    [Fact]
    public void PctOff_100Percent_NoSavings()
    {
        // 100% הנחה לא הגיוני — מדלגים
        var promo  = MakePromo("PCT_OFF", discountPct: 100m);
        var result = PromoEngine.Apply(10m, 1, [promo]);
        Assert.Equal(0m, result.Savings);
    }

    // ── MULTI_BUY ─────────────────────────────────────────────

    [Fact]
    public void MultiBuy_ThreeForTen_ExactBundle()
    {
        // 3 ב-₪10 — קנה 3 יחידות
        var promo  = MakePromo("MULTI_BUY", discountedPrice: 10m, minQty: 3);
        var result = PromoEngine.Apply(4m, 3, [promo]); // רגיל: 3×4=12
        Assert.Equal(10m, result.FinalCost);
        Assert.Equal(2m, result.Savings);
    }

    [Fact]
    public void MultiBuy_ThreeForTen_SevenUnits()
    {
        // 3 ב-₪10, קנה 7: floor(7/3)=2 חבילות + 1 בודד במחיר רגיל
        // 2×10 + 1×4 = 24
        var promo  = MakePromo("MULTI_BUY", discountedPrice: 10m, minQty: 3);
        var result = PromoEngine.Apply(4m, 7, [promo]); // רגיל: 7×4=28
        Assert.Equal(24m, result.FinalCost);
        Assert.Equal(4m, result.Savings);
    }

    [Fact]
    public void MultiBuy_LessThanMinQty_NoSavings()
    {
        // 3 ב-₪10, קנה 2 — לא מגיעים לסף
        var promo  = MakePromo("MULTI_BUY", discountedPrice: 10m, minQty: 3);
        var result = PromoEngine.Apply(4m, 2, [promo]);
        Assert.Equal(0m, result.Savings);
    }

    // ── BUY_GET ────────────────────────────────────────────────

    [Fact]
    public void BuyGet_Buy2Get1_ThreeUnits()
    {
        // קנה 2 קבל 1 חינם — 3 יחידות = משלם על 2
        var promo  = MakePromo("BUY_GET", minQty: 2, rewardQty: 1);
        var result = PromoEngine.Apply(10m, 3, [promo]);
        Assert.Equal(20m, result.FinalCost);   // 2 × 10
        Assert.Equal(10m, result.Savings);     // 1 חינם
    }

    [Fact]
    public void BuyGet_Buy2Get1_SixUnits()
    {
        // 6 יחידות: 2 קבוצות של (2+1) → משלם 4
        var promo  = MakePromo("BUY_GET", minQty: 2, rewardQty: 1);
        var result = PromoEngine.Apply(10m, 6, [promo]);
        Assert.Equal(40m, result.FinalCost);
        Assert.Equal(20m, result.Savings);
    }

    [Fact]
    public void BuyGet_Buy2Get1_TwoUnits_NoFreeItem()
    {
        // קנה 2, לא הגענו לגבול קבוצה (צריך 3) → לא חינם
        var promo  = MakePromo("BUY_GET", minQty: 2, rewardQty: 1);
        var result = PromoEngine.Apply(10m, 2, [promo]);
        Assert.Equal(0m, result.Savings);  // 2 יחידות, אין קבוצה שלמה
    }

    [Fact]
    public void BuyGet_Buy1Get1_FourUnits()
    {
        // 1+1 חינם: 4 יחידות → משלמים על 2
        var promo  = MakePromo("BUY_GET", minQty: 1, rewardQty: 1);
        var result = PromoEngine.Apply(10m, 4, [promo]);
        Assert.Equal(20m, result.FinalCost);
        Assert.Equal(20m, result.Savings);
    }

    // ── ללא מבצע ──────────────────────────────────────────────

    [Fact]
    public void NoPromos_ReturnsRegularTotal()
    {
        var result = PromoEngine.Apply(10m, 3, []);
        Assert.Equal(30m, result.FinalCost);
        Assert.Equal(0m, result.Savings);
        Assert.Null(result.AppliedPromo);
    }

    [Fact]
    public void ZeroQuantity_ReturnsZero()
    {
        var promo  = MakePromo("PRICE_CUT", discountedPrice: 5m);
        var result = PromoEngine.Apply(10m, 0, [promo]);
        Assert.Equal(0m, result.FinalCost);
        Assert.Equal(0m, result.Savings);
    }

    // ── מועדון ─────────────────────────────────────────────────

    [Fact]
    public void MemberOnly_NonMember_PromoSkipped()
    {
        var promo  = MakePromo("PRICE_CUT", discountedPrice: 5m, memberOnly: true);
        var result = PromoEngine.Apply(10m, 1, [promo], isMember: false);
        Assert.Equal(0m, result.Savings); // דלג
    }

    [Fact]
    public void MemberOnly_Member_PromoApplied()
    {
        var promo  = MakePromo("PRICE_CUT", discountedPrice: 5m, memberOnly: true);
        var result = PromoEngine.Apply(10m, 1, [promo], isMember: true);
        Assert.Equal(5m, result.FinalCost);
        Assert.Equal(5m, result.Savings);
    }

    // ── בחירת המבצע הטוב ביותר ────────────────────────────────

    [Fact]
    public void MultiplePromos_BestSavingsWins()
    {
        var weak  = MakePromo("PCT_OFF", discountPct: 10m);      // חיסכון ₪1
        var strong= MakePromo("PRICE_CUT", discountedPrice: 6m); // חיסכון ₪4
        var result = PromoEngine.Apply(10m, 1, [weak, strong]);
        Assert.Equal(4m, result.Savings);
        Assert.Same(strong, result.AppliedPromo);
    }

    // ── ApplyToBasket ─────────────────────────────────────────

    [Fact]
    public void ApplyToBasket_MixedItems_CorrectTotal()
    {
        var items = new List<BasketItem>
        {
            Item(1, "חלב",   10m, qty: 2),   // PRICE_CUT → 7.5×2=15 (חיסכון 5)
            Item(2, "לחם",    8m, qty: 1),   // BUY_GET → אין מבצע, מחיר רגיל
            Item(3, "ביצים", 20m, qty: 1),   // PCT_OFF 25% → 15 (חיסכון 5)
        };

        var promos = new Dictionary<int, IReadOnlyList<Promotion>>
        {
            [1] = [MakePromo("PRICE_CUT", discountedPrice: 7.5m)],
            [3] = [MakePromo("PCT_OFF", discountPct: 25m)],
        };

        var result = PromoEngine.ApplyToBasket(items, promos);

        // ללא מבצעים: 20+8+20=48. עם מבצעים: 15+8+15=38
        Assert.Equal(38m, result.FinalCost);
        Assert.Equal(10m, result.TotalSavings);
        Assert.Equal(2, result.Details.Count); // 2 פריטים עם מבצע
    }

    [Fact]
    public void ApplyToBasket_NoPromos_RegularPrices()
    {
        var items = new List<BasketItem>
        {
            Item(1, "חלב", 10m, qty: 2),
            Item(2, "לחם",  8m, qty: 1),
        };

        var result = PromoEngine.ApplyToBasket(items, new Dictionary<int, IReadOnlyList<Promotion>>());

        Assert.Equal(28m, result.FinalCost);
        Assert.Equal(0m, result.TotalSavings);
        Assert.Empty(result.Details);
    }

    [Fact]
    public void ApplyToBasket_SavingsOrderedByAmount()
    {
        var items = new List<BasketItem>
        {
            Item(1, "מוצר A", 10m, qty: 1),  // חיסכון 3
            Item(2, "מוצר B", 20m, qty: 1),  // חיסכון 8
        };
        var promos = new Dictionary<int, IReadOnlyList<Promotion>>
        {
            [1] = [MakePromo("PRICE_CUT", discountedPrice: 7m)],
            [2] = [MakePromo("PRICE_CUT", discountedPrice: 12m)],
        };

        var result = PromoEngine.ApplyToBasket(items, promos);
        // הפריט עם החיסכון הגדול (B=8) צריך להיות ראשון
        Assert.Equal(8m, result.Details.OrderByDescending(d => d.Savings).First().Savings);
        Assert.Equal(11m, result.TotalSavings);
    }
}

// ── Stacking Tests ────────────────────────────────────────────

public sealed class PromoStackingTests
{
    private static Promotion MakeExclusive(
        string type,
        decimal? discountedPrice = null,
        decimal? discountPct     = null,
        int minQty               = 1,
        int? rewardQty           = null,
        bool memberOnly          = false)
        => new()
        {
            PromoId = 1, StoreId = 1, ProductId = 1,
            PromoType = type, StackingMode = "EXCLUSIVE",
            MinQty = minQty, DiscountedPrice = discountedPrice,
            DiscountPct = discountPct, RewardQty = rewardQty,
            IsMemberOnly = memberOnly, IsActive = true,
            Description = $"{type} exclusive"
        };

    private static Promotion MakeAdditive(
        string type,
        decimal? discountPct = null,
        decimal? fixedPrice  = null,
        bool memberOnly      = false)
        => new()
        {
            PromoId = 2, StoreId = 1, ProductId = 1,
            PromoType = type, StackingMode = "ADDITIVE",
            MinQty = 1, DiscountPct = discountPct,
            DiscountedPrice = fixedPrice,
            IsMemberOnly = memberOnly, IsActive = true,
            Description = $"{type} additive"
        };

    // ── בלעדי + ADDITIVE ──────────────────────────────────────

    [Fact]
    public void Stacking_ExclusivePriceCut_PlusMemberPct_CorrectOrder()
    {
        // מחיר רגיל ₪100
        // EXCLUSIVE: מחיר מבצע ₪80 (חיסכון ₪20)
        // ADDITIVE:  5% הנחת מועדון על ₪80 → ₪76 (חיסכון נוסף ₪4)
        // סה"כ: ₪76, חיסכון ₪24
        var excl = MakeExclusive("PRICE_CUT", discountedPrice: 80m);
        var add  = MakeAdditive("PCT_OFF", discountPct: 5m, memberOnly: true);

        var result = PromoEngine.Apply(100m, 1, [excl, add], isMember: true);

        Assert.Equal(76m,  result.FinalCost);
        Assert.Equal(24m,  result.Savings);
        Assert.Same(excl,  result.AppliedPromo);
        Assert.Single(result.AppliedAdditives);
    }

    [Fact]
    public void Stacking_MultiBuy_PlusMemberPct()
    {
        // 3 ב-₪10 (מחיר רגיל ₪4 ליחידה = ₪12 ל-3)
        // EXCLUSIVE MULTI_BUY → ₪10 ל-3 (חיסכון ₪2)
        // ADDITIVE 10% מועדון על ₪10 → ₪9 (חיסכון נוסף ₪1)
        // סה"כ: ₪9, חיסכון ₪3
        var excl = MakeExclusive("MULTI_BUY", discountedPrice: 10m, minQty: 3);
        var add  = MakeAdditive("PCT_OFF", discountPct: 10m, memberOnly: true);

        var result = PromoEngine.Apply(4m, 3, [excl, add], isMember: true);

        Assert.Equal(9m,  result.FinalCost);
        Assert.Equal(3m,  result.Savings);
        Assert.Same(excl, result.AppliedPromo);
        Assert.Single(result.AppliedAdditives);
    }

    [Fact]
    public void Stacking_TwoAdditives_BothApplied()
    {
        // ללא EXCLUSIVE — שני ADDITIVE: 10% + 5%
        // מחיר ₪100 → 10% → ₪90 → 5% → ₪85.50
        var add1 = MakeAdditive("PCT_OFF", discountPct: 10m);
        var add2 = MakeAdditive("PCT_OFF", discountPct: 5m);

        var result = PromoEngine.Apply(100m, 1, [add1, add2]);

        Assert.Equal(85.50m, result.FinalCost);
        Assert.Equal(14.50m, result.Savings);
        Assert.Null(result.AppliedPromo);
        Assert.Equal(2, result.AppliedAdditives.Count);
    }

    // ── בחירת EXCLUSIVE הטוב ביותר ────────────────────────────

    [Fact]
    public void Stacking_TwoExclusives_BestWins_ThenAdditive()
    {
        // EXCLUSIVE A: ₪70 (חיסכון ₪30)
        // EXCLUSIVE B: ₪60 (חיסכון ₪40) ← מנצח
        // ADDITIVE:  5% → על ₪60 = ₪57
        var exclA = MakeExclusive("PRICE_CUT", discountedPrice: 70m);
        var exclB = MakeExclusive("PRICE_CUT", discountedPrice: 60m);
        var add   = MakeAdditive("PCT_OFF", discountPct: 5m, memberOnly: true);

        var result = PromoEngine.Apply(100m, 1, [exclA, exclB, add], isMember: true);

        Assert.Equal(57m,  result.FinalCost);
        Assert.Equal(43m,  result.Savings);
        Assert.Same(exclB, result.AppliedPromo);  // B ניצח
    }

    // ── מועדון ─────────────────────────────────────────────────

    [Fact]
    public void Stacking_MemberAdditive_SkippedForNonMember()
    {
        var excl = MakeExclusive("PRICE_CUT", discountedPrice: 80m);
        var add  = MakeAdditive("PCT_OFF", discountPct: 5m, memberOnly: true);

        // לא חבר מועדון — ADDITIVE של מועדון לא מופעל
        var result = PromoEngine.Apply(100m, 1, [excl, add], isMember: false);

        Assert.Equal(80m,  result.FinalCost);
        Assert.Equal(20m,  result.Savings);
        Assert.Empty(result.AppliedAdditives);
    }

    [Fact]
    public void Stacking_MemberAdditive_AppliedForMember()
    {
        var excl = MakeExclusive("PRICE_CUT", discountedPrice: 80m);
        var add  = MakeAdditive("PCT_OFF", discountPct: 5m, memberOnly: true);

        var result = PromoEngine.Apply(100m, 1, [excl, add], isMember: true);

        Assert.Equal(76m, result.FinalCost);
        Assert.Single(result.AppliedAdditives);
    }

    // ── BUY_GET + ADDITIVE ────────────────────────────────────

    [Fact]
    public void Stacking_BuyGet_PlusMemberDiscount()
    {
        // קנה 2 קבל 1 חינם (3 יחידות × ₪10 = ₪30, משלמים ₪20)
        // ADDITIVE 10%: על ₪20 → ₪18
        var excl = MakeExclusive("BUY_GET", minQty: 2, rewardQty: 1);
        var add  = MakeAdditive("PCT_OFF", discountPct: 10m, memberOnly: true);

        var result = PromoEngine.Apply(10m, 3, [excl, add], isMember: true);

        // BUY_GET: משלמים על 2 = ₪20, ADDITIVE 10% = ₪18
        Assert.Equal(18m,  result.FinalCost);
        Assert.Equal(12m,  result.Savings);
        Assert.Same(excl,  result.AppliedPromo);
    }

    // ── basket stacking ───────────────────────────────────────

    [Fact]
    public void Stacking_ApplyToBasket_MixedStackingModes()
    {
        var items = new List<BasketItem>
        {
            new(1, "חלב",   10m, 2),   // EXCLUSIVE 7.5 + ADDITIVE 5% = 14.25
            new(2, "לחם",   8m,  1),   // ללא מבצע = 8
            new(3, "שמפו",  20m, 3),   // BUY_GET 2+1, 3 יח' = 40
        };

        var promos = new Dictionary<int, IReadOnlyList<Promotion>>
        {
            [1] = [
                MakeExclusive("PRICE_CUT", discountedPrice: 7.5m),
                MakeAdditive("PCT_OFF", discountPct: 5m)
            ],
            [3] = [MakeExclusive("BUY_GET", minQty: 2, rewardQty: 1)],
        };

        var result = PromoEngine.ApplyToBasket(items, promos);

        // חלב: 2×7.5=15 → 5% → 14.25
        // לחם: 8 (ללא מבצע)
        // שמפו: 2×20=40
        Assert.Equal(62.25m, result.FinalCost);
        Assert.True(result.TotalSavings > 0);
        Assert.Equal(2, result.Details.Count);  // 2 פריטים עם חיסכון
    }
}
