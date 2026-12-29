namespace SuperWaze.Api.Domain;

// ── Vehicle Types reference table (3NF fix) ──────────────────
public sealed class VehicleTypeInfo
{
    public int    VehicleTypeId     { get; set; } = 1;  // FK → vehicle_types, default=1 (רכב פרטי)
    public string VehicleName       { get; set; } = "";
    public double DefaultLPer100Km  { get; set; }
    public double DefaultKwhPerKm   { get; set; }
    public string FuelType          { get; set; } = "gas";  // gas | electric | none
}

// ── Zone Catalog (3NF fix — extracted from categories) ───────
public sealed class ZoneCatalog
{
    public string ZoneCode    { get; set; } = "";
    public string ZoneName    { get; set; } = "";
    public int    AisleOrder  { get; set; } = 99;
}

// ── Store Metadata ────────────────────────────────────────────
public sealed class StoreChain  { public int ChainId { get; set; } public string ChainName { get; set; } = ""; public string ChainCode { get; set; } = ""; public string ChainType { get; set; } = "grocery"; public DateTimeOffset? LastEtlSuccessAt { get; set; } public int? LastEtlItemCount { get; set; } public string? SourceType { get; set; } public string Status { get; set; } = "unknown"; public string? BlockerReason { get; set; } }
public sealed class StoreFormat { public int FormatId { get; set; } public int ChainId { get; set; } public string FormatCode { get; set; } = "STANDARD"; public string FormatName { get; set; } = ""; public string? Description { get; set; } }
public sealed class Store       { public int StoreId { get; set; } public int ChainId { get; set; } public int? FormatId { get; set; } public string BranchName { get; set; } = ""; public string City { get; set; } = ""; public string? Address { get; set; } public string? BranchCode { get; set; } public double? Latitude { get; set; } public double? Longitude { get; set; } public bool IsActive { get; set; } = true; }

// ── Product Catalog ───────────────────────────────────────────
// Category.ZoneId is FK to zone_catalog (3NF fix — removed ZoneCode + AisleOrder)
public sealed class Category { public int CategoryId { get; set; } public string CategoryName { get; set; } = ""; public string? ZoneId { get; set; } }
public sealed class Product  { public int ProductId { get; set; } public string Barcode { get; set; } = ""; public string ProductName { get; set; } = ""; public string? Manufacturer { get; set; } public int? CategoryId { get; set; } public bool IsWeighted { get; set; } public bool IsPrivateLabel { get; set; } public string Unit { get; set; } = "unit"; public int AvgPickSec { get; set; } = 28; }

// ── Pricing ───────────────────────────────────────────────────
// All timestamp fields are DateTimeOffset — Npgsql 8 requires DateTimeOffset for TIMESTAMPTZ columns.
public sealed class StorePriceLatest { public int StoreId { get; set; } public int ProductId { get; set; } public decimal Price { get; set; } public decimal? UnitPrice { get; set; } public DateOnly? PriceUpdateDate { get; set; } public DateTimeOffset UpdatedAt { get; set; } }

// ── Shopping Lists ────────────────────────────────────────────
public sealed class ShoppingList { public int ListId { get; set; } public int UserId { get; set; } public string ListName { get; set; } = ""; }
// Constraint UNIQUE(list_id, product_id) is enforced at DB level (V005)
public sealed class ShoppingListItem
{
    public int    ItemId     { get; set; }
    public int    ListId     { get; set; }
    public int    ProductId  { get; set; }
    public double Quantity   { get; set; }
    // V009: pending / checked / not_found
    public string ItemStatus { get; set; } = "pending";
}

// ── Navigation ────────────────────────────────────────────────
public sealed class StoreZone { public int StoreId { get; set; } public string ZoneCode { get; set; } = ""; public string ZoneName { get; set; } = ""; public double MapX { get; set; } public double MapY { get; set; } public int DisplayOrder { get; set; } = 99; }

// ── Queue Reports ─────────────────────────────────────────────
// 3NF fix: DB CHECK constraint ensures wait_level is consistent with actual_wait_min
// (when actual_wait_min IS NULL, wait_level can be any valid 0-3 value — user estimate)
public sealed class QueueReport
{
    public int    ReportId       { get; set; }
    public int    StoreId        { get; set; }
    public int?   UserId         { get; set; }
    public int    WaitLevel      { get; set; }  // 0=None 1=Short 2=Medium 3=Long
    public double? ActualWaitMin { get; set; }  // measured minutes (optional)
    public DateTimeOffset ReportedAt      { get; set; }
    public DateTimeOffset EffectiveAtUtc  { get; set; }
    public int    Source         { get; set; }  // QueueReportSource enum
    public string? CheckoutType { get; set; }  // regular/express/self (V008)
    public long?  VisitId       { get; set; }  // FK to user_store_visits (V008)
}

// ── Queue Stats (merged store_hourly_stats + store_queue_state) ──
// Deduplication fix: eliminates avg_wait_minutes ≈ mean_minutes inconsistency
public sealed class StoreQueueStat
{
    public int    StoreId    { get; set; }
    public int    DayOfWeek  { get; set; }
    public int    HourOfDay  { get; set; }
    // Long-term historical EWMA (slow alpha — former store_hourly_stats)
    public double AvgWaitMinutes { get; set; }
    public int    ReportCount    { get; set; }  // cumulative all-time count
    // Short-term live EWMA with outlier bounds (former store_queue_state)
    public double MeanMinutes        { get; set; }
    public double MedianMinutes      { get; set; }
    public double MadLower           { get; set; }
    public double MadUpper           { get; set; }
    public int    RecentReportCount  { get; set; }  // capped recent window
    public DateTimeOffset LastUpdatedUtc { get; set; }
}

// ── Auth ──────────────────────────────────────────────────────
public sealed class RefreshToken { public long RefreshTokenId { get; set; } public int UserId { get; set; } public string TokenHash { get; set; } = ""; public DateTimeOffset ExpiresAt { get; set; } public DateTimeOffset CreatedAt { get; set; } public DateTimeOffset? RevokedAt { get; set; } public string? ReplacedByTokenHash { get; set; } }

// ── Promotions (Promo Engine) ─────────────────────────────────
// promo_type: PRICE_CUT | MULTI_BUY | BUY_GET | PCT_OFF | OTHER
public sealed class Promotion
{
    public long    PromoId         { get; set; }
    public int     StoreId         { get; set; }
    public string? Barcode         { get; set; }
    public int?    ProductId       { get; set; }
    public string  PromoType       { get; set; } = "OTHER";
    public string? Description     { get; set; }
    public DateOnly? StartDate     { get; set; }
    public DateOnly? EndDate       { get; set; }
    // Structured engine fields — no runtime raw_json parsing
    public int     MinQty          { get; set; } = 1;   // trigger threshold
    public int?    MaxQty          { get; set; }        // NULL = unlimited
    public decimal? DiscountPct    { get; set; }        // 20.00 = 20%
    public decimal? DiscountedPrice{ get; set; }        // fixed price per unit
    public int?    RewardQty       { get; set; }        // free units in BUY_GET
    public bool    IsMemberOnly    { get; set; }
    public bool    IsActive        { get; set; } = true;
    // EXCLUSIVE: winner-takes-all | ADDITIVE: stacks on top of best exclusive
    public string  StackingMode    { get; set; } = "EXCLUSIVE";
    public DateTimeOffset UpdatedAt{ get; set; }
}

// ── Store Visit ───────────────────────────────────────────────
public sealed class UserStoreVisit
{
    public long   VisitId          { get; set; }
    public int?   UserId           { get; set; }
    public int    StoreId          { get; set; }
    public DateTimeOffset EnteredAt{ get; set; }
    public DateTimeOffset? ExitedAt{ get; set; }
    public bool   CartMode         { get; set; }
    public double? EntryLat        { get; set; }
    public double? EntryLon        { get; set; }
    public double? ExitLat         { get; set; }
    public double? ExitLon         { get; set; }
    public double? TotalMinutes    { get; set; }
    public int    CalibrationCount      { get; set; }
    // V009: מתי לחץ "הולך לקופה"
    public DateTimeOffset? HeadingToCheckoutAt { get; set; }
}

// ── Checkout Event — ground truth לmodel ────────────────────
public sealed class CheckoutEvent
{
    public long   EventId          { get; set; }
    public long   VisitId          { get; set; }
    public int    StoreId          { get; set; }
    public double? Lat             { get; set; }
    public double? Lon             { get; set; }
    // מיקום נרמל 0-1 ביחס לציר כניסה→יציאה
    public double? NormX           { get; set; }
    public double? NormY           { get; set; }
    public int    StandingSeconds  { get; set; }
    public string? CheckoutType   { get; set; }  // regular/express/self
    public double? ActualWaitMin  { get; set; }
    public int    DayOfWeek       { get; set; }
    public int    HourOfDay       { get; set; }
    public bool   ConfirmedByUser { get; set; } = true;
    public DateTimeOffset ReportedAt { get; set; }
}

// ── Checkout Lane — קופה מזוהה ע"י GMM ──────────────────────
public sealed class CheckoutLane
{
    public int    LaneId          { get; set; }
    public int    StoreId         { get; set; }
    public string? LaneType       { get; set; }  // regular/express/self/unknown
    // Centroid (מיקום נרמל)
    public double CentroidX       { get; set; }
    public double CentroidY       { get; set; }
    // Uncertainty
    public double StdX            { get; set; } = 0.05;
    public double StdY            { get; set; } = 0.05;
    // סטטיסטיקות
    public double AvgWaitMin      { get; set; } = 4.0;
    public int    SampleCount     { get; set; }
    public bool   IsActive        { get; set; } = true;
    public DateTimeOffset LastUpdated { get; set; }
}

// ── User Clubs (Personalized Discounts — V014) ────────────────
// discount_source: 'user_defined' | 'admin' | 'official'
// NEVER present user_defined discounts as official chain promotions.
public sealed class UserClub
{
    public int      ClubId          { get; set; }
    public int      UserId          { get; set; }
    public int?     ChainId         { get; set; }  // NULL = applies to all chains
    public string   ClubName        { get; set; } = "";
    public decimal? DiscountPct     { get; set; }
    public decimal? DiscountFixed   { get; set; }
    public decimal? MinBasketAmount { get; set; }
    // 'user_defined' | 'admin' | 'official' — always kept separate from promos
    public string   DiscountSource  { get; set; } = "user_defined";
    public string?  Notes           { get; set; }
    public bool     IsActive        { get; set; } = true;
    public DateOnly? ValidFrom      { get; set; }
    public DateOnly? ValidTo        { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
