using SuperWaze.Api.Domain;
using SuperWaze.Api.Services;

namespace SuperWaze.Api.Dtos;

public sealed record RegisterRequest(string Email, string Password, string? DisplayName);
public sealed record LoginRequest(string Email, string Password);
public sealed record RefreshRequest(string RefreshToken);
// FIX #5: RefreshToken removed from response body — delivered only via HttpOnly cookie
public sealed record AuthResponse(string AccessToken, string RefreshToken, int ExpiresInSeconds);

// FIX #9: optional City so the user can search any city, not just "אשדוד"
// V014: ApplyClubs — include user-defined club discounts in the basket comparison
public sealed record PredictRequest(int ListId, ScenarioMinutes Scenario, SortMode SortMode, string? City = null, bool ApplyClubs = false);

// ── Promo summary shown per store card ───────────────────────
public sealed record PromoSummaryDto(
    decimal TotalSavings,
    int     PromoCount,
    IReadOnlyList<PromoItemDto> TopPromos);  // top 3 promos for UI display

public sealed record PromoItemDto(
    string ProductName,
    decimal Savings,
    string PromoDescription);  // V20: was Description → frontend expects promoDescription

// ── Main store result card ────────────────────────────────────

// ── Queue estimates per lane (v14) ───────────────────────────

/// תחזית תור לסוג קופה אחד
public sealed record LaneQueueEstimate(
    string LaneType,      // "regular" / "self" / "express"
    double WaitMinutes,
    string Source,        // "mmC" / "ewma" / "default"
    string Confidence);   // "high" / "medium" / "low"

/// תמונת מצב מלאה של תורים לסניף — כל הlanes
public sealed record StoreQueueEstimates(
    IReadOnlyList<LaneQueueEstimate> Lanes,  // רשימה גמישה — לא שדות קשיחים
    double GlobalEwmaMinutes);               // fallback reference תמיד קיים

// ── שורת מוצר בסל (לתצוגת "עוד פרטים") ───────────────────────
public sealed record BasketLineDto(
    int     ProductId,
    string  ProductName,
    string  Barcode,
    double  Quantity,
    string  Unit,
    decimal UnitPrice,    // מחיר ליחידה בסניף זה
    decimal LineTotal,    // UnitPrice × Quantity
    bool    HasPromo,     // האם חל מבצע על המוצר בסניף זה
    decimal PromoSavings, // חסכון מהמבצע (0 אם אין)
    string? PromoDescription);

// ── מוצר שחסר מחיר בסניף ──────────────────────────────────────
public sealed record MissingLineDto(
    int    ProductId,
    string ProductName,
    string Barcode,
    double Quantity);

// ── Club Discount (V014) — user-defined, never official ──────
// discount_source is always passed through so the UI can label it correctly.
public sealed record ClubDiscountDto(
    decimal Savings,
    string  ClubName,
    string  DiscountSource,  // always 'user_defined' from ClubsController
    string  Note);           // e.g., "הנחה זו לפי הגדרת המשתמש — אין אימות רשמי"

// ── Club CRUD DTOs ────────────────────────────────────────────
public sealed record CreateClubRequest(
    int?    ChainId,
    string  ClubName,
    decimal? DiscountPct,
    decimal? DiscountFixed,
    decimal? MinBasketAmount,
    string? Notes,
    DateOnly? ValidFrom,
    DateOnly? ValidTo);

public sealed record ClubDto(
    int      ClubId,
    int?     ChainId,
    string?  ChainName,
    string   ClubName,
    decimal? DiscountPct,
    decimal? DiscountFixed,
    decimal? MinBasketAmount,
    string   DiscountSource,
    string?  Notes,
    bool     IsActive,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    DateTimeOffset CreatedAt);

public sealed record StoreCardDto(
    int     StoreId,
    string  ChainName,
    string  BranchName,
    string  City,
    double  TravelMinutesOneWay,
    double  InStoreMinutes,
    double  QueueMinutes,
    double  TotalMinutesRoundTrip,
    decimal BasketCost,          // לאחר מבצעים (official, unchanged)
    decimal BasketCostRegular,   // לפני מבצעים (לתצוגת "חסכת X₪")
    decimal FuelCost,
    decimal TimeCost,
    decimal NetCost,
    bool    IsBestNet,
    bool    IsCheapest,
    bool    IsFastest,
    PromoSummaryDto Promos,      // פירוט מבצעים
    IReadOnlyList<LaneQueueEstimate> QueueByLane,   // תורים per-lane (v14)
    int     CoveredCount,        // כמה מוצרים מהרשימה נמצאו בסניף
    int     MissingCount,        // כמה חסרים
    IReadOnlyList<BasketLineDto> Items,             // פירוט מחירים פר-מוצר
    IReadOnlyList<MissingLineDto> MissingItems,    // מוצרים ללא מחיר בסניף
    ClubDiscountDto? ClubDiscount = null);          // V014: user-defined club discount (optional)

public sealed record PredictResponse(ScenarioMinutes Scenario, SortMode SortMode, List<StoreCardDto> Stores);

public sealed record NavigationStepDto(int StepNumber, string ZoneCode, string ZoneName, List<string> Items, int WalkSeconds);
public sealed record NavigationResponse(int StoreId, string StoreName, double EstimatedWalkMinutes, List<NavigationStepDto> Steps);

public sealed record QueueReportRequest(int StoreId, WaitLevel WaitLevel, double? ActualWaitMin);

// FIX #14: moved from inside QueueController to proper Dtos file
public sealed record ArrivalRequest(int StoreId);

public sealed record QueuePrediction(
    int StoreId,
    DateTimeOffset NowUtc,
    double MeanMinutes,
    double P50Minutes,
    double P80Minutes,
    string Confidence,
    int RecentReportCount,
    string SourceUsed
);

public sealed record QueueHistoryBucket(
    DateTimeOffset BucketUtc,
    double MeanMinutes,
    double P50Minutes,
    double P80Minutes,
    int ReportCount
);

// ── Basket endpoint response (standalone) ────────────────────
public sealed record BasketDetailResponse(
    int     StoreId,
    decimal BasketCost,
    decimal BasketCostRegular,
    decimal TotalSavings,
    int     Covered,
    int     Missing,
    IReadOnlyList<PromoItemDto> PromoDetails);

// ── Catalog page response (V014) ─────────────────────────────
public sealed record CatalogPage(
    int    Total,
    int    Page,
    int    PageSize,
    int    TotalPages,
    IReadOnlyList<SuperWaze.Api.Controllers.ProductSearchResult> Items);
