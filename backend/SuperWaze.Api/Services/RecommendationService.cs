using Microsoft.EntityFrameworkCore;
using SuperWaze.Api.Data;
using SuperWaze.Api.Domain;
using SuperWaze.Api.Dtos;
using SuperWaze.Api.Middleware;

namespace SuperWaze.Api.Services;

public sealed class RecommendationService
{
    private readonly AppDbContext _db;
    private readonly IQueueService _queue;
    private readonly TimeService _time;
    private readonly TrafficService _traffic;
    private static readonly Serilog.ILogger Log = Serilog.Log.ForContext<RecommendationService>();

    public RecommendationService(
        AppDbContext db, IQueueService queue,
        TimeService time, TrafficService traffic)
    { _db = db; _queue = queue; _time = time; _traffic = traffic; }

    public async Task<PredictResponse> PredictAsync(int userId, PredictRequest req, CancellationToken ct)
    {
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) throw new UnauthorizedAccessException("User not found.");

        var list = await _db.ShoppingLists.AsNoTracking()
            .FirstOrDefaultAsync(l => l.ListId == req.ListId && l.UserId == userId, ct);
        if (list is null) throw new DomainNotFoundException("Shopping list not found.");

        var items = await _db.ShoppingListItems.AsNoTracking()
            .Where(i => i.ListId == req.ListId).ToListAsync(ct);
        if (items.Count == 0) throw new DomainValidationException("Shopping list is empty.");

        string city = req.City ?? user.PreferredCity ?? "";

        // הסר סניפי דמו/Pilot — הם נתוני בדיקה ולא חלק מהשוואה אמיתית
        var storeQuery = _db.Stores.AsNoTracking()
            .Where(s => s.IsActive
                     && !s.BranchName.Contains("דמו")
                     && !s.BranchName.Contains("Pilot"));
        if (!string.IsNullOrWhiteSpace(city))
            storeQuery = storeQuery.Where(s => s.City == city);

        var stores = await storeQuery
            .Join(_db.StoreChains.AsNoTracking(), s => s.ChainId, c => c.ChainId,
                (s, c) => new { Store = s, ChainName = c.ChainName })
            .ToListAsync(ct);

        // PERF: the per-store loop below computes traffic + queue + NetCost for every
        // store (O(stores)), which made /predict take 6-80s. Cap to the nearest N
        // stores to the user so the comparison stays fast — a shopper only cares about
        // nearby branches anyway. Nearest-first by squared geo-distance (cheap).
        const int MaxStoresToEvaluate = 60;
        if (stores.Count > MaxStoresToEvaluate)
        {
            double uLat = user.HomeLatitude ?? 31.5, uLng = user.HomeLongitude ?? 34.9;
            stores = stores
                .OrderBy(r =>
                {
                    double dLat = (r.Store.Latitude ?? uLat) - uLat;
                    double dLng = (r.Store.Longitude ?? uLng) - uLng;
                    return dLat * dLat + dLng * dLng;
                })
                .Take(MaxStoresToEvaluate)
                .ToList();
        }

        var productIds   = items.Select(i => i.ProductId).ToArray();
        int itemCount    = items.Count;

        // ── V014: load user clubs if requested ───────────────────
        // Separated into chain-specific and all-chain (null ChainId) to avoid nullable key warnings.
        var clubsByChainId     = new Dictionary<int, List<Domain.UserClub>>();
        var clubsForAllChains  = new List<Domain.UserClub>();
        if (req.ApplyClubs)
        {
            var today0 = DateOnly.FromDateTime(DateTime.UtcNow);
            var clubs = await _db.UserClubs.AsNoTracking()
                .Where(c => c.UserId == userId && c.IsActive
                         && (c.ValidFrom == null || c.ValidFrom <= today0)
                         && (c.ValidTo   == null || c.ValidTo   >= today0))
                .ToListAsync(ct);
            foreach (var club in clubs)
            {
                if (club.ChainId.HasValue)
                {
                    if (!clubsByChainId.TryGetValue(club.ChainId.Value, out var chainClubList))
                        clubsByChainId[club.ChainId.Value] = chainClubList = new List<Domain.UserClub>();
                    chainClubList.Add(club);
                }
                else
                {
                    clubsForAllChains.Add(club);
                }
            }
        }

        // מטא-דאטה למוצרים שברשימה (שם, ברקוד, יחידה, משקלי) — שאילתה אחת
        var productMeta = await _db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.ProductId))
            .Select(p => new { p.ProductId, p.ProductName, p.Barcode, p.Unit, p.IsWeighted })
            .ToDictionaryAsync(p => p.ProductId, ct);

        int weightedCount = productMeta.Values.Count(p => p.IsWeighted);
        int regularCount  = itemCount - weightedCount;

        var storeIds = stores.Select(r => r.Store.StoreId).ToArray();

        // ── 1. שלוף מחירים בשאילתה אחת ─────────
        var allPriceRows = await _db.StorePricesLatest.AsNoTracking()
            .Where(p => storeIds.Contains(p.StoreId) && productIds.Contains(p.ProductId))
            .Select(p => new { p.StoreId, p.ProductId, p.Price })
            .ToListAsync(ct);

        var pricesByStore = allPriceRows
            .GroupBy(p => p.StoreId)
            .ToDictionary(g => g.Key,
                g => g.ToDictionary(x => x.ProductId, x => x.Price));

        // ── 2. שלוף מבצעים פעילים לכל הסניפים בשאילתה אחת ────
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var allPromos = await _db.Promotions.AsNoTracking()
            .Where(p => storeIds.Contains(p.StoreId)
                     && p.IsActive
                     && p.ProductId != null
                     && productIds.Contains(p.ProductId!.Value)
                     && (p.StartDate == null || p.StartDate <= today)
                     && (p.EndDate   == null || p.EndDate   >= today))
            .ToListAsync(ct);

        // אינדקס: storeId → productId → רשימת מבצעים
        var promoIndex = allPromos
            .GroupBy(p => p.StoreId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<int, IReadOnlyList<Promotion>>)g
                    .GroupBy(p => p.ProductId!.Value)
                    .ToDictionary(
                        pg => pg.Key,
                        pg => (IReadOnlyList<Promotion>)pg
                            .OrderByDescending(p => p.IsMemberOnly)
                            .ThenByDescending(p => p.DiscountPct ?? 0)
                            .ToList()));

        // ── 3. תחזיות תורים ─────────────────────────────────────
        var departure = DateTimeOffset.UtcNow.AddMinutes((int)req.Scenario);
        var queueByStore = await _queue.GetBulkQueueEstimatesAsync(storeIds, departure, ct);

        // ── 4. פרמטרי נסיעה ─────────────────────────────────────
        var vehicleType = await _db.VehicleTypes.AsNoTracking()
            .FirstOrDefaultAsync(v => v.VehicleTypeId == user.VehicleTypeId, ct);
        double lPer100Km   = user.KmPerLiterOverride ?? vehicleType?.DefaultLPer100Km ?? 8.2;
        bool isPedestrian  = vehicleType?.FuelType == "none";

        // ── 5. חישוב כרטיסייה לכל סניף ─────────────────────────
        var cards = new List<StoreCardDto>();

        foreach (var row in stores)
        {
            var store = row.Store;
            // Safety fallback: Israel geographic centre — used only when user/store coordinates are null
            const double DefaultLat = 31.80;
            const double DefaultLng = 34.90;
            double userLat  = user.HomeLatitude  ?? DefaultLat;
            double userLng  = user.HomeLongitude ?? DefaultLng;
            double storeLat = store.Latitude     ?? DefaultLat;
            double storeLng = store.Longitude    ?? DefaultLng;

            var storeMap    = pricesByStore.TryGetValue(store.StoreId, out var sm) ? sm : null;
            var storePromos = promoIndex.TryGetValue(store.StoreId, out var sp)
                ? sp
                : (IReadOnlyDictionary<int, IReadOnlyList<Promotion>>)new Dictionary<int, IReadOnlyList<Promotion>>();

            // בנה רשימת BasketItem + רשימת חוסרים
            var basketItems  = new List<BasketItem>(itemCount);
            var missingLines = new List<MissingLineDto>();
            decimal regularTotal = 0m;
            int covered = 0, missing = 0;

            foreach (var it in items)
            {
                productMeta.TryGetValue(it.ProductId, out var meta);
                string pName = meta?.ProductName ?? $"מוצר #{it.ProductId}";
                string pBarcode = meta?.Barcode ?? "";

                if (storeMap != null && storeMap.TryGetValue(it.ProductId, out var price))
                {
                    basketItems.Add(new BasketItem(it.ProductId, pName, price, it.Quantity));
                    regularTotal += price * (decimal)it.Quantity;
                    covered++;
                }
                else
                {
                    missing++;
                    missingLines.Add(new MissingLineDto(it.ProductId, pName, pBarcode, it.Quantity));
                }
            }

            if (covered == 0) continue;
            regularTotal = decimal.Round(regularTotal, 2);

            // הפעל מנוע מבצעים
            var promoResult = PromoEngine.ApplyToBasket(basketItems, storePromos, isMember: false);
            decimal basketAfterPromo = promoResult.FinalCost;
            decimal savings          = promoResult.TotalSavings;

            // מפה productId → (חסכון, תיאור) לבניית שורות הסל
            var promoByProduct = promoResult.Details
                .ToDictionary(d => d.ProductId, d => (d.Savings, d.PromoDescription));

            // בנה שורות מוצר מפורטות לתצוגת "עוד פרטים"
            var basketLines = new List<BasketLineDto>(basketItems.Count);
            foreach (var bi in basketItems)
            {
                productMeta.TryGetValue(bi.ProductId, out var meta);
                bool hasPromo = promoByProduct.TryGetValue(bi.ProductId, out var pInfo);
                basketLines.Add(new BasketLineDto(
                    bi.ProductId,
                    bi.ProductName,
                    meta?.Barcode ?? "",
                    bi.Quantity,
                    meta?.Unit ?? "unit",
                    decimal.Round(bi.RegularPrice, 2),
                    decimal.Round(bi.RegularPrice * (decimal)bi.Quantity, 2),
                    hasPromo,
                    hasPromo ? pInfo.Savings : 0m,
                    hasPromo ? pInfo.PromoDescription : null));
            }

            // ── V014: compute club discount (user_defined, informational only) ──
            // Applied to regularTotal (pre-promo) separately from official promos.
            // Stacking with promos is unknown → shown as independent alternative, not combined.
            ClubDiscountDto? clubDiscount = null;
            if (req.ApplyClubs)
            {
                var applicable = new List<Domain.UserClub>();
                if (clubsByChainId.TryGetValue(store.ChainId, out var chainSpecific))
                    applicable.AddRange(chainSpecific);
                applicable.AddRange(clubsForAllChains);

                decimal bestSavings = 0m;
                string bestClubName = "";
                string bestNote = "הנחה זו לפי הגדרת המשתמש — אין אימות רשמי";

                foreach (var club in applicable)
                {
                    if (club.MinBasketAmount.HasValue && regularTotal < club.MinBasketAmount.Value)
                        continue;
                    decimal clubSavings = 0m;
                    if (club.DiscountPct is > 0)
                        clubSavings = decimal.Round(regularTotal * club.DiscountPct.Value / 100m, 2);
                    else if (club.DiscountFixed is > 0)
                        clubSavings = club.DiscountFixed.Value;

                    if (clubSavings > bestSavings)
                    {
                        bestSavings = clubSavings;
                        bestClubName = club.ClubName;
                        bestNote = club.Notes ?? bestNote;
                    }
                }

                if (bestSavings > 0)
                    clubDiscount = new ClubDiscountDto(bestSavings, bestClubName, "user_defined",
                        $"{bestNote} — לא ניתן לשלב עם מבצעים ללא אימות");
            }

            // TODO: TrafficService נקרא N פעמים — לשקול Google Distance Matrix batch
            double travel = await _traffic.GetTravelMinutesOneWayAsync(
                userLat, userLng,
                storeLat, storeLng,
                req.Scenario, departure);

            double inStore  = _time.EstimateInStoreMinutes(regularCount, weightedCount, user.ShoppingSpeedFactor);
            double checkout = _time.EstimateCheckoutServiceMinutes(itemCount);
            var estimates   = queueByStore.TryGetValue(store.StoreId, out var est)
                                ? est
                                : new StoreQueueEstimates([], 4.0);
            var selectedLane = LaneSelector.Select(estimates, userPreferredLane: null);
            double queueMins = selectedLane.WaitMinutes;
            double queue     = _time.AdjustQueueByScenario(queueMins, req.Scenario);
            double total    = travel * 2 + inStore + checkout + queue;

            double distKm = MathHelpers.HaversineKm(
                userLat, userLng,
                storeLat, storeLng);

            decimal fuel     = isPedestrian ? 0m
                : (decimal)((distKm * 2 * lPer100Km / 100.0) * user.FuelPricePerLiter);
            decimal timeCost = (decimal)((total / 60.0) * user.ValueOfTimePerHour);
            decimal net      = basketAfterPromo + fuel + timeCost;

            // בנה PromoSummary לתצוגה — עד 3 מבצעים מובילים
            var topPromos = promoResult.Details
                .OrderByDescending(d => d.Savings)
                .Take(3)
                .Select(d => new PromoItemDto(d.ProductName, d.Savings, d.PromoDescription))
                .ToList();

            var promoSummary = new PromoSummaryDto(savings, topPromos.Count, topPromos);

            cards.Add(new StoreCardDto(
                store.StoreId, row.ChainName, store.BranchName, store.City,
                travel, inStore + checkout, queue, total,
                decimal.Round(basketAfterPromo, 2),  // BasketCost — לאחר מבצעים (official)
                regularTotal,                          // BasketCostRegular — לפני מבצעים
                decimal.Round(fuel, 2),
                decimal.Round(timeCost, 2),
                decimal.Round(net, 2),
                false, false, false,
                promoSummary,
                estimates.Lanes,
                covered,
                missing,
                basketLines,
                missingLines,
                clubDiscount));
        }

        // ── 6. מיין ─────────────────────────────────────────────
        // כיסוי מוצרים תחילה: סניף שמכסה יותר פריטים מהרשימה תמיד מדורג מעל
        // סניף שמכסה פחות. אחרת סניף עם 1/7 מוצרים (סל חלקי וזול) היה "מנצח"
        // סניף עם 7/7 — מטעה את המשתמש. בתוך אותה רמת כיסוי ממיינים לפי המדד
        // שהמשתמש בחר (הזול / המהיר / המשוקלל).
        Func<StoreCardDto, decimal> metric = req.SortMode switch
        {
            SortMode.PriceOnly => c => c.BasketCost,
            SortMode.TimeOnly  => c => (decimal)c.TotalMinutesRoundTrip,
            _                  => c => c.NetCost
        };
        cards = cards
            .OrderByDescending(c => c.CoveredCount)
            .ThenBy(metric)
            .ToList();

        if (cards.Count > 0)
        {
            // התגיות (מומלץ / הזול / המהיר) מחושבות רק בקרב הסניפים בעלי הכיסוי
            // הגבוה ביותר — כדי שלא נסמן סל חלקי כ"הזול ביותר" או "המומלץ".
            int maxCovered  = cards.Max(c => c.CoveredCount);
            var topCoverage = cards.Where(c => c.CoveredCount == maxCovered).ToList();
            int cheapest = topCoverage.MinBy(c => c.BasketCost)!.StoreId;
            int fastest  = topCoverage.MinBy(c => c.TotalMinutesRoundTrip)!.StoreId;
            int best     = topCoverage.MinBy(c => c.NetCost)!.StoreId;
            cards = cards.Select(c => c with
            {
                IsCheapest = c.StoreId == cheapest,
                IsFastest  = c.StoreId == fastest,
                IsBestNet  = c.StoreId == best
            }).ToList();
        }

        Log.Information(
            "Predict completed userId={UserId} listId={ListId} city={City} stores={Count}",
            userId, req.ListId, city, cards.Count);

        return new PredictResponse(req.Scenario, req.SortMode, cards);
    }
}
