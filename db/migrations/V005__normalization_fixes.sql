-- SuperWaze V005: Normalization Fixes
-- Fixes: 3NF violations, referential integrity gaps, missing constraints
-- Safe to run on existing databases — uses IF NOT EXISTS / ADD COLUMN IF NOT EXISTS
-- Run OUTSIDE a transaction only for the CONCURRENTLY index at the bottom.
-- All other statements run inside a single transaction.

BEGIN;

-- ─────────────────────────────────────────────────────────────
-- FIX #1 — 3NF: vehicle_types reference table
-- Eliminates transitive dependency: AppUser → vehicle_type → km_per_liter default
-- ─────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS vehicle_types (
    vehicle_type_id       INT              PRIMARY KEY,
    vehicle_name          VARCHAR(60)      NOT NULL,
    default_l_per_100km   DOUBLE PRECISION NOT NULL,  -- 0 for electric (uses kWh)
    default_kwh_per_km    DOUBLE PRECISION NOT NULL DEFAULT 0,
    fuel_type             VARCHAR(10)      NOT NULL    -- 'gas' | 'electric' | 'diesel'
);

INSERT INTO vehicle_types (vehicle_type_id, vehicle_name, default_l_per_100km, default_kwh_per_km, fuel_type)
VALUES
    (0, 'רכב קטן',    6.5,  0.0,  'gas'),
    (1, 'רכב בינוני', 8.2,  0.0,  'gas'),
    (2, 'SUV / ג''יפ', 11.0, 0.0,  'gas'),
    (3, 'חשמלי',      0.0,  0.19, 'electric'),
    (4, 'היברידי',    5.5,  0.0,  'gas'),
    (5, 'הליכה / אופניים', 0.0, 0.0, 'none')
ON CONFLICT (vehicle_type_id) DO NOTHING;

-- Add missing AspNetUsers columns (EF Identity table created at runtime)
-- NOTE: AspNetUsers must already exist (EF creates it on first startup)
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'AspNetUsers') THEN
        ALTER TABLE "AspNetUsers"
            ADD COLUMN IF NOT EXISTS vehicle_type_id       INT              NOT NULL DEFAULT 0
                REFERENCES vehicle_types(vehicle_type_id),
            ADD COLUMN IF NOT EXISTS km_per_liter_override DOUBLE PRECISION,          -- NULL = use vehicle default
            ADD COLUMN IF NOT EXISTS fuel_price_per_liter  DOUBLE PRECISION NOT NULL DEFAULT 6.78,
            ADD COLUMN IF NOT EXISTS value_of_time_per_hour DOUBLE PRECISION NOT NULL DEFAULT 60.0,
            ADD COLUMN IF NOT EXISTS shopping_speed_factor  DOUBLE PRECISION NOT NULL DEFAULT 1.0,
            ADD COLUMN IF NOT EXISTS preferred_checkout     INT              NOT NULL DEFAULT 2,
            ADD COLUMN IF NOT EXISTS preferred_city        TEXT             NOT NULL DEFAULT 'אשדוד',
            ADD COLUMN IF NOT EXISTS home_latitude         DOUBLE PRECISION,
            ADD COLUMN IF NOT EXISTS home_longitude        DOUBLE PRECISION,
            ADD COLUMN IF NOT EXISTS display_name          VARCHAR(120);
    END IF;
END;
$$;

-- ─────────────────────────────────────────────────────────────
-- FIX #2 — 3NF/BCNF: zone_catalog
-- Eliminates transitive dependency: categories → zone_code → aisle_order
-- ─────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS zone_catalog (
    zone_code   VARCHAR(30)  PRIMARY KEY,
    zone_name   VARCHAR(120) NOT NULL,
    aisle_order INT          NOT NULL DEFAULT 99
);

-- Migrate distinct zones from categories into zone_catalog
INSERT INTO zone_catalog (zone_code, zone_name, aisle_order)
SELECT DISTINCT
    zone_code,
    zone_code,   -- zone_name = zone_code as placeholder; update manually later
    COALESCE(MIN(aisle_order), 99)
FROM categories
WHERE zone_code IS NOT NULL
GROUP BY zone_code
ON CONFLICT (zone_code) DO NOTHING;

-- Add FK from categories to zone_catalog
ALTER TABLE categories
    ADD COLUMN IF NOT EXISTS zone_id VARCHAR(30) REFERENCES zone_catalog(zone_code);

-- Populate zone_id from existing zone_code values
UPDATE categories SET zone_id = zone_code WHERE zone_code IS NOT NULL;

-- Drop old denormalized columns from categories
-- (aisle_order now lives in zone_catalog; zone_code replaced by zone_id FK)
ALTER TABLE categories
    DROP COLUMN IF EXISTS aisle_order,
    DROP COLUMN IF EXISTS zone_code;

-- ─────────────────────────────────────────────────────────────
-- FIX #3 — 3NF: queue_reports wait_level consistency
-- Prevents inconsistency between actual_wait_min and wait_level
-- ─────────────────────────────────────────────────────────────

-- CHECK constraint: when actual_wait_min is provided, wait_level must match
ALTER TABLE queue_reports
    DROP CONSTRAINT IF EXISTS chk_wait_level_consistent;

ALTER TABLE queue_reports
    ADD CONSTRAINT chk_wait_level_consistent CHECK (
        actual_wait_min IS NULL   -- user reported level only (no timer) — always valid
        OR (actual_wait_min <= 0   AND wait_level = 0)   -- ללא תור
        OR (actual_wait_min <= 5   AND wait_level = 1)   -- קצר (1–5 דק')
        OR (actual_wait_min <= 15  AND wait_level = 2)   -- בינוני (5–15 דק')
        OR (actual_wait_min > 15   AND wait_level = 3)   -- ארוך (15+ דק')
    );

-- ─────────────────────────────────────────────────────────────
-- FIX #4 — Deduplication: merge store_hourly_stats + store_queue_state
-- Both tables share the same PK (store_id, day_of_week, hour_of_day)
-- and store overlapping queue time data. Merged into store_queue_stats.
-- ─────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS store_queue_stats (
    store_id            INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    day_of_week         INT              NOT NULL CHECK (day_of_week BETWEEN 0 AND 6),
    hour_of_day         INT              NOT NULL CHECK (hour_of_day BETWEEN 0 AND 23),
    -- Long-term historical EWMA (was store_hourly_stats.avg_wait_minutes)
    avg_wait_minutes    DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    report_count        INT              NOT NULL DEFAULT 0,     -- cumulative all-time
    -- Short-term live EWMA with outlier bounds (was store_queue_state)
    mean_minutes        DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    median_minutes      DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    mad_lower           DOUBLE PRECISION NOT NULL DEFAULT 0.0,
    mad_upper           DOUBLE PRECISION NOT NULL DEFAULT 8.0,
    recent_report_count INT              NOT NULL DEFAULT 0,     -- capped recent window
    last_updated_utc    TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    PRIMARY KEY (store_id, day_of_week, hour_of_day)
);

CREATE INDEX IF NOT EXISTS idx_store_queue_stats_updated
    ON store_queue_stats (last_updated_utc DESC);

-- Migrate existing data from both old tables into the merged one
INSERT INTO store_queue_stats (
    store_id, day_of_week, hour_of_day,
    avg_wait_minutes, report_count,
    mean_minutes, median_minutes, mad_lower, mad_upper,
    recent_report_count, last_updated_utc
)
SELECT
    COALESCE(h.store_id, q.store_id),
    COALESCE(h.day_of_week, q.day_of_week),
    COALESCE(h.hour_of_day, q.hour_of_day),
    COALESCE(h.avg_wait_minutes, q.mean_minutes, 4.0),
    COALESCE(h.report_count, 0),
    COALESCE(q.mean_minutes, h.avg_wait_minutes, 4.0),
    COALESCE(q.median_minutes, h.avg_wait_minutes, 4.0),
    COALESCE(q.mad_lower, 0.0),
    COALESCE(q.mad_upper, 8.0),
    COALESCE(q.recent_report_count, 0),
    GREATEST(
        COALESCE(h.last_updated, '2000-01-01'::timestamptz),
        COALESCE(q.last_updated_utc, '2000-01-01'::timestamptz)
    )
FROM store_hourly_stats h
FULL OUTER JOIN store_queue_state q
    ON  h.store_id    = q.store_id
    AND h.day_of_week = q.day_of_week
    AND h.hour_of_day = q.hour_of_day
ON CONFLICT (store_id, day_of_week, hour_of_day) DO NOTHING;

-- Drop old tables (data preserved in store_queue_stats)
DROP TABLE IF EXISTS store_hourly_stats;
DROP TABLE IF EXISTS store_queue_state;

-- ─────────────────────────────────────────────────────────────
-- FIX #5 — Referential integrity: FK shopping_lists → AspNetUsers
-- ─────────────────────────────────────────────────────────────

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'AspNetUsers') THEN
        IF NOT EXISTS (
            SELECT 1 FROM information_schema.table_constraints
            WHERE table_name = 'shopping_lists'
              AND constraint_name = 'fk_shopping_lists_user'
        ) THEN
            ALTER TABLE shopping_lists
                ADD CONSTRAINT fk_shopping_lists_user
                FOREIGN KEY (user_id) REFERENCES "AspNetUsers"(id)
                ON DELETE CASCADE
                DEFERRABLE INITIALLY DEFERRED;
        END IF;
    END IF;
END;
$$;

-- ─────────────────────────────────────────────────────────────
-- FIX #6 — Referential integrity: FK refresh_tokens → AspNetUsers
-- ─────────────────────────────────────────────────────────────

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_name = 'AspNetUsers') THEN
        IF NOT EXISTS (
            SELECT 1 FROM information_schema.table_constraints
            WHERE table_name = 'refresh_tokens'
              AND constraint_name = 'fk_refresh_tokens_user'
        ) THEN
            ALTER TABLE refresh_tokens
                ADD CONSTRAINT fk_refresh_tokens_user
                FOREIGN KEY (user_id) REFERENCES "AspNetUsers"(id)
                ON DELETE CASCADE
                DEFERRABLE INITIALLY DEFERRED;
        END IF;
    END IF;
END;
$$;

-- ─────────────────────────────────────────────────────────────
-- FIX #7 — Missing constraint: shopping_list_items uniqueness
-- Prevents same product appearing twice in same list
-- ─────────────────────────────────────────────────────────────

-- Remove duplicate rows first (keep lowest item_id per list+product pair)
DELETE FROM shopping_list_items
WHERE item_id NOT IN (
    SELECT MIN(item_id)
    FROM shopping_list_items
    GROUP BY list_id, product_id
);

ALTER TABLE shopping_list_items
    DROP CONSTRAINT IF EXISTS uq_list_product;

ALTER TABLE shopping_list_items
    ADD CONSTRAINT uq_list_product UNIQUE (list_id, product_id);

COMMIT;

-- ─────────────────────────────────────────────────────────────
-- CONCURRENTLY indexes — must run OUTSIDE transaction
-- ─────────────────────────────────────────────────────────────

CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_store_queue_stats_store
    ON store_queue_stats (store_id, day_of_week, hour_of_day);

CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_categories_zone
    ON categories (zone_id);
