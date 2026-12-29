-- SuperWaze V006: Promo Engine — structured promotion fields
-- Adds normalized columns to promotions table so the engine can calculate
-- discounts without parsing raw_json at runtime.
--
-- Promo types supported:
--   PRICE_CUT   — fixed discounted price per unit
--   MULTI_BUY   — buy MinQty units for a fixed total (e.g. 3 for ₪10)
--   BUY_GET     — buy N get M free (e.g. buy 2 get 1)
--   PCT_OFF     — percentage discount per unit
--   OTHER       — raw_json only; engine skips structured calc

BEGIN;

-- ── Add structured columns to promotions ─────────────────────
ALTER TABLE promotions
    ADD COLUMN IF NOT EXISTS min_qty          INT              NOT NULL DEFAULT 1,
    ADD COLUMN IF NOT EXISTS max_qty          INT,             -- NULL = unlimited
    ADD COLUMN IF NOT EXISTS discount_pct     NUMERIC(5,2),   -- e.g. 20.00 = 20%
    ADD COLUMN IF NOT EXISTS discounted_price NUMERIC(10,2),  -- fixed price per unit after discount
    ADD COLUMN IF NOT EXISTS reward_qty       INT,            -- free items in buy-N-get-M
    ADD COLUMN IF NOT EXISTS is_member_only   BOOLEAN         NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS is_active        BOOLEAN         NOT NULL DEFAULT TRUE;

-- Normalize promo_type to our canonical set
UPDATE promotions SET promo_type = 'OTHER'
WHERE promo_type NOT IN ('PRICE_CUT','MULTI_BUY','BUY_GET','PCT_OFF','OTHER');

-- Index for fast active-promo lookup by store + product + date
CREATE INDEX IF NOT EXISTS idx_promotions_active
    ON promotions (store_id, product_id, is_active, start_date, end_date)
    WHERE is_active = TRUE;

-- Mark old rows that have no useful structured data as inactive
-- so the engine doesn't try to parse them
UPDATE promotions
SET is_active = FALSE
WHERE discounted_price IS NULL
  AND discount_pct     IS NULL
  AND reward_qty       IS NULL
  AND promo_type NOT IN ('PRICE_CUT', 'PCT_OFF', 'MULTI_BUY', 'BUY_GET');

COMMIT;

-- ── Back-fill structured fields from raw_json ─────────────────
-- Run this after updating the ETL to produce structured rows.
-- For existing raw_json rows: try to extract common field names
-- used by Israeli chain XML files.
BEGIN;

UPDATE promotions SET
    discounted_price = (raw_json->>'DiscountedPrice')::NUMERIC,
    promo_type       = 'PRICE_CUT',
    is_active        = TRUE
WHERE raw_json ? 'DiscountedPrice'
  AND (raw_json->>'DiscountedPrice') ~ '^\d+(\.\d+)?$'
  AND discounted_price IS NULL;

UPDATE promotions SET
    discount_pct = (raw_json->>'DiscountPercent')::NUMERIC,
    promo_type   = 'PCT_OFF',
    is_active    = TRUE
WHERE raw_json ? 'DiscountPercent'
  AND (raw_json->>'DiscountPercent') ~ '^\d+(\.\d+)?$'
  AND discount_pct IS NULL;

UPDATE promotions SET
    min_qty          = COALESCE((raw_json->>'MinQty')::INT, 2),
    reward_qty       = COALESCE((raw_json->>'GiftQty')::INT, (raw_json->>'FreeQty')::INT, 1),
    promo_type       = 'BUY_GET',
    is_active        = TRUE
WHERE (raw_json ? 'GiftQty' OR raw_json ? 'FreeQty')
  AND reward_qty IS NULL;

UPDATE promotions SET
    min_qty          = COALESCE((raw_json->>'MinQty')::INT, 2),
    discounted_price = (raw_json->>'ClubPrice')::NUMERIC,
    promo_type       = 'MULTI_BUY',
    is_member_only   = TRUE,
    is_active        = TRUE
WHERE raw_json ? 'ClubPrice'
  AND (raw_json->>'ClubPrice') ~ '^\d+(\.\d+)?$'
  AND discounted_price IS NULL;

COMMIT;
