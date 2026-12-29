# SuperWaze — Migration History

## V001 — Initial Schema
Fresh database baseline. Run first on any new database.

## V002 — Concurrent Indexes
Performance indexes on queue_reports. Must run **outside** a transaction block.

## V003 — Add store_queue_state
Backfill migration for databases created before store_queue_state was added to V001.
Safe to re-run (IF NOT EXISTS).

## V004 — Column & Table Fixes
Backfill migration for various column additions and table renames.
Safe to re-run (IF NOT EXISTS / ADD COLUMN IF NOT EXISTS).

## V005 — Normalization Fixes (3NF + Referential Integrity)

Fixes all issues identified in the normalization analysis:

### 3NF Fix #1 — vehicle_types reference table
- **Problem:** `AppUser.VehicleTypeId → KmPerLiter` transitive dependency. Default fuel
  consumption was stored per-user instead of per-vehicle-type.
- **Fix:** New `vehicle_types` table with `default_l_per_100km`. AppUser now stores
  `vehicle_type_id` (FK) + optional `km_per_liter_override` (NULL = use vehicle default).

### 3NF/BCNF Fix #2 — zone_catalog extracted from categories
- **Problem:** `categories.zone_code → aisle_order` transitive dependency. Two categories
  in the same zone could have different `aisle_order` values — inconsistency impossible to prevent.
- **Fix:** New `zone_catalog` table. `categories` now has `zone_id` FK instead of
  inline `zone_code` + `aisle_order`.

### 3NF Fix #3 — queue_reports consistency constraint
- **Problem:** `actual_wait_min → wait_level` functional dependency allowed
  contradictory data (e.g., 25-minute wait stored as `wait_level=0` / "no queue").
- **Fix:** `CHECK (chk_wait_level_consistent)` ensures `wait_level` matches
  `actual_wait_min` ranges when the measured time is provided.

### Deduplication Fix #4 — merge store_hourly_stats + store_queue_state
- **Problem:** Both tables shared PK `(store_id, day_of_week, hour_of_day)` and stored
  overlapping queue time fields (`avg_wait_minutes ≈ mean_minutes`). Updates to one
  table could diverge from the other.
- **Fix:** Merged into single `store_queue_stats` table. Data migrated via FULL OUTER
  JOIN. Old tables dropped.

### Referential Integrity Fix #5 — shopping_lists → AspNetUsers
- **Problem:** `shopping_lists.user_id` had no FK to `AspNetUsers`. Orphan rows
  possible on user deletion.
- **Fix:** FK added with `ON DELETE CASCADE DEFERRABLE INITIALLY DEFERRED`.

### Referential Integrity Fix #6 — refresh_tokens → AspNetUsers
- **Problem:** `refresh_tokens.user_id` had no FK to `AspNetUsers`. Same orphan risk.
- **Fix:** FK added with `ON DELETE CASCADE DEFERRABLE INITIALLY DEFERRED`.

### Constraint Fix #7 — shopping_list_items uniqueness
- **Problem:** No `UNIQUE(list_id, product_id)` — same product could appear twice
  in the same shopping list with conflicting quantities.
- **Fix:** `UNIQUE` constraint added. Duplicate rows (keep lowest item_id) removed first.

## V006 — Promo Engine (structured promotions)

Transforms the `promotions` table from a raw-JSON store into a fully structured
engine-ready schema. The `BasketService` and `RecommendationService` now apply
real promotional discounts to basket calculations.

### Structured fields added to `promotions`
- `min_qty` — minimum quantity to trigger the promotion
- `max_qty` — maximum quantity at discounted rate (NULL = unlimited)
- `discount_pct` — percentage discount (e.g. 20.00 = 20% off)
- `discounted_price` — fixed unit price after discount
- `reward_qty` — number of free items (BUY_GET type)
- `is_member_only` — club card required flag
- `is_active` — allows soft-disabling without delete

### Promo types (canonical)
| Type | Logic |
|------|-------|
| `PRICE_CUT` | Fixed discounted price per unit |
| `PCT_OFF` | Percentage discount per unit |
| `MULTI_BUY` | Buy MinQty for DiscountedPrice total (e.g. 3 for ₪10) |
| `BUY_GET` | Buy MinQty get RewardQty free (e.g. buy 2 get 1) |
| `OTHER` | Unstructured — raw_json only, no engine calc |

### Engine logic (PromoEngine.cs)
- Multiple promos per product → **best savings wins**
- Member-only promos skipped for non-member users
- Results include `TotalSavings` and per-item breakdown for UI display

### New index
`idx_promotions_active` — partial index on `(store_id, product_id)` for active
promotions, filtered by `is_active = TRUE`. Avoids full-table scan on each
basket calculation.

### ETL update (import_promosfull_stream.py)
- Parses structured fields from Israeli XML transparency format
- Handles varied field names across chains (ClubPrice, DiscountedPrice, GiftQty…)
- Falls back gracefully to `OTHER` type for unrecognized promo structures

## V007 — Promo Stacking Mode

פותר את בעיית כפל המבצעים — מבצע מועדון שמצטרף למבצע כמות.

### שדה חדש: `stacking_mode VARCHAR(20) DEFAULT 'EXCLUSIVE'`
- `EXCLUSIVE` — מבצע בלעדי: הגדול ביותר מנצח, השאר נזרקים
- `ADDITIVE`  — מבצע נוסף: מוחל על גבי ה-EXCLUSIVE שנבחר

### אלגוריתם חדש ב-PromoEngine (שני שלבים):
1. מכל ה-EXCLUSIVE — בחר את זה עם החיסכון הגדול → מחיר ביניים
2. הפעל כל ה-ADDITIVE על גבי מחיר הביניים (לפי סדר גודל)

### ETL: `detect_stacking_mode()` חדשה
- מועדון (is_member_only) → ADDITIVE אוטומטית
- PCT_OFF ≤ 10% → ADDITIVE
- שדות XML מפורשים (StackingType, AllowStacking) → לפי ערך
- כל השאר → EXCLUSIVE

## V010 — food-and-dining Integration (v18)

**מקור:** ניתוח אינטגרציה food-and-dining-master → SuperWaze

### שינויי DB
- `products` — הוסף `manufacturer VARCHAR(200)`, `is_private_label BOOLEAN`
- `store_prices_latest` — הוסף `unit_price NUMERIC(10,2)`, `price_update_date DATE`
- `store_chains` — הוסף `last_etl_success_at TIMESTAMPTZ`, `last_etl_item_count INT`

### שינויי ETL
- `import_pricesfull_stream.py` — שוכתב: 7 שדות חדשים מה-XML, encoding fallback, private label
- `import_promosfull_stream.py` — encoding fallback
- `import_storesfull_stream.py` — encoding fallback
- `hebrew_nlp.py` — manufacturer bonus/penalty ב-fuzzy matching
- `chains_config.json` — URLs ממשלתיים + update_time + alt_base fallback
- `nightly-etl.yml` — הוזז מ-04:00 ל-06:00

### שינויי Backend
- `Entities.cs` — Product.Manufacturer, Product.IsPrivateLabel, StorePriceLatest.UnitPrice, StorePriceLatest.PriceUpdateDate, StoreChain.LastEtlSuccessAt

## V013 — Chain Registry (2026-06-19)

Adds chain registry fields to `store_chains` and inserts missing chains.

### Schema changes
- `store_chains` — adds `source_type VARCHAR(30)`, `status VARCHAR(20) DEFAULT 'unknown'`, `blocker_reason TEXT`
- Inserts FRESHMARKET and DOR_ALON chain rows
- Seeds `source_type` and `status` for all 25 known chains

### Status values
- `supported` — real data imported and visible in API/UI (Shufersal, Yohananof, Tiv Taam, Osher Ad, Rami Levy)
- `partial` — importer implemented, not yet run or pending verification (Freshmarket, Keshet, Dor Alon, Victory, Machsanei HaShuk, Carrefour group)
- `blocked` — importer not possible without external info (Hazi Hinam, AM:PM, Super-Pharm, etc.)
- `unknown` — default for newly added chains

### New API endpoint
`GET /api/chains` — public, no auth required. Returns live-computed stats (stores_count, products_count, prices_count, promotions_count) per chain plus registry metadata.

### New frontend page
`/coverage` — Data Coverage page showing all 25 chains with status badges, counts, last import time, and blocker descriptions.

## V011 — ETL Schema Fixes (2026-06-18)

Adds two unique indexes required for the ETL `ON CONFLICT` upserts to work.
EF Core migrations did not generate these; without them both ETL import scripts
fail with "there is no unique or exclusion constraint matching the ON CONFLICT
specification".

Safe to re-run (`IF NOT EXISTS`). No data is modified.

### Indexes added
- `idx_products_barcode` — `UNIQUE ON products(barcode)` — enables `ON CONFLICT (barcode)` in `import_pricesfull_stream.py`
- `idx_stores_chain_branch` — `UNIQUE ON stores(chain_id, branch_code)` — enables `ON CONFLICT (chain_id, branch_code)` in `import_storesfull_stream.py`
