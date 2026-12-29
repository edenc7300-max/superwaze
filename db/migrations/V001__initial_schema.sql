-- SuperWaze V001: Complete Initial Schema
-- Authoritative. Matches schema_postgres.sql exactly.
-- Run: psql -d superwaze -f db/migrations/V001__initial_schema.sql
--
-- NOTE: user_id columns in shopping_lists and refresh_tokens reference
-- AspNetUsers (Identity) which is created by EF at startup, not here.
-- FK constraints to AspNetUsers are intentionally omitted from SQL;
-- the relationship is enforced at the application layer via EF.

BEGIN;

-- ─────────────────────────────────────────────
-- STORE METADATA
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS store_chains (
    chain_id   SERIAL       PRIMARY KEY,
    chain_name VARCHAR(120) NOT NULL UNIQUE,
    chain_code VARCHAR(40)  NOT NULL UNIQUE,
    chain_type VARCHAR(20)  NOT NULL DEFAULT 'grocery',
    created_at TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS store_formats (
    format_id   SERIAL       PRIMARY KEY,
    chain_id    INT          NOT NULL REFERENCES store_chains(chain_id) ON DELETE CASCADE,
    format_code VARCHAR(30)  NOT NULL,
    format_name VARCHAR(120) NOT NULL,
    description TEXT,
    is_active   BOOLEAN      NOT NULL DEFAULT TRUE,
    UNIQUE(chain_id, format_code)
);

CREATE TABLE IF NOT EXISTS chain_aliases (
    alias_id   SERIAL       PRIMARY KEY,
    chain_id   INT          NOT NULL REFERENCES store_chains(chain_id) ON DELETE CASCADE,
    alias      VARCHAR(200) NOT NULL,
    alias_type VARCHAR(20)  NOT NULL DEFAULT 'name',
    UNIQUE(chain_id, alias)
);

CREATE TABLE IF NOT EXISTS stores (
    store_id    SERIAL           PRIMARY KEY,
    chain_id    INT              NOT NULL REFERENCES store_chains(chain_id),
    format_id   INT              REFERENCES store_formats(format_id),
    branch_name VARCHAR(160)     NOT NULL,
    city        VARCHAR(80)      NOT NULL,
    address     TEXT,
    branch_code VARCHAR(80),
    latitude    DOUBLE PRECISION,
    longitude   DOUBLE PRECISION,
    source      VARCHAR(30)      NOT NULL DEFAULT 'seed',
    is_active   BOOLEAN          NOT NULL DEFAULT TRUE,
    created_at  TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    updated_at  TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    UNIQUE(chain_id, branch_code)
);

CREATE INDEX IF NOT EXISTS idx_stores_city ON stores(city);
CREATE INDEX IF NOT EXISTS idx_stores_loc  ON stores(latitude, longitude);

-- ─────────────────────────────────────────────
-- PRODUCT CATALOG
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS categories (
    category_id   SERIAL       PRIMARY KEY,
    category_name VARCHAR(120) NOT NULL UNIQUE,
    zone_code     VARCHAR(30),
    aisle_order   INT          NOT NULL DEFAULT 99
);

CREATE TABLE IF NOT EXISTS products (
    product_id   SERIAL       PRIMARY KEY,
    barcode      VARCHAR(50)  NOT NULL UNIQUE,
    product_name VARCHAR(260) NOT NULL,
    category_id  INT          REFERENCES categories(category_id),
    is_weighted  BOOLEAN      NOT NULL DEFAULT FALSE,
    unit         VARCHAR(20)  NOT NULL DEFAULT 'unit',
    avg_pick_sec INT          NOT NULL DEFAULT 28,
    created_at   TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    updated_at   TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

-- ─────────────────────────────────────────────
-- PRICING
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS store_prices_latest (
    store_id   INT           NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    product_id INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    price      NUMERIC(10,2) NOT NULL,
    updated_at TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    PRIMARY KEY(store_id, product_id)
);

CREATE INDEX IF NOT EXISTS idx_prices_latest_updated ON store_prices_latest(updated_at);

CREATE TABLE IF NOT EXISTS store_price_changes (
    change_id  BIGSERIAL     PRIMARY KEY,
    store_id   INT           NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    product_id INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    old_price  NUMERIC(10,2),
    new_price  NUMERIC(10,2) NOT NULL,
    changed_at TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    run_id     VARCHAR(40)
);

CREATE INDEX IF NOT EXISTS idx_price_changes_store_date ON store_price_changes(store_id, changed_at DESC);
CREATE INDEX IF NOT EXISTS idx_price_changes_product    ON store_price_changes(product_id, changed_at DESC);

CREATE TABLE IF NOT EXISTS store_prices_daily (
    day_date   DATE          NOT NULL,
    store_id   INT           NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    product_id INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    price      NUMERIC(10,2) NOT NULL,
    PRIMARY KEY(day_date, store_id, product_id)
);

CREATE INDEX IF NOT EXISTS idx_prices_daily_store ON store_prices_daily(store_id, day_date DESC);

-- ─────────────────────────────────────────────
-- SHOPPING LISTS
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS shopping_lists (
    list_id    SERIAL       PRIMARY KEY,
    -- user_id references AspNetUsers (managed by EF Identity, created at runtime)
    user_id    INT          NOT NULL,
    list_name  VARCHAR(120) NOT NULL,
    created_at TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_shopping_lists_user ON shopping_lists(user_id);

CREATE TABLE IF NOT EXISTS shopping_list_items (
    item_id    SERIAL           PRIMARY KEY,
    list_id    INT              NOT NULL REFERENCES shopping_lists(list_id) ON DELETE CASCADE,
    product_id INT              NOT NULL REFERENCES products(product_id),
    quantity   DOUBLE PRECISION NOT NULL DEFAULT 1.0
);

CREATE INDEX IF NOT EXISTS idx_shopping_list_items_list ON shopping_list_items(list_id);

-- ─────────────────────────────────────────────
-- QUEUE DATA
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS queue_reports (
    report_id        SERIAL           PRIMARY KEY,
    store_id         INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    -- user_id nullable: geofence auto-reports have no authenticated user
    user_id          INT,
    wait_level       INT              NOT NULL,  -- 0=None 1=Short 2=Medium 3=Long
    actual_wait_min  DOUBLE PRECISION,
    reported_at      TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    effective_at_utc TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    source           INT              NOT NULL DEFAULT 0  -- 0=Manual 1=Geofence 2=Admin
);

CREATE INDEX IF NOT EXISTS idx_queue_reports_store_effective ON queue_reports(store_id, effective_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_queue_reports_reported_at     ON queue_reports(store_id, reported_at DESC);

CREATE TABLE IF NOT EXISTS store_hourly_stats (
    store_id         INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    day_of_week      INT              NOT NULL,  -- 0=Sun … 6=Sat
    hour_of_day      INT              NOT NULL,
    avg_wait_minutes DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    report_count     INT              NOT NULL DEFAULT 0,
    last_updated     TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    PRIMARY KEY(store_id, day_of_week, hour_of_day)
);

-- Live queue state (updated on every report via EWMA)
CREATE TABLE IF NOT EXISTS store_queue_state (
    store_id            INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    day_of_week         INT              NOT NULL,
    hour_of_day         INT              NOT NULL,
    mean_minutes        DOUBLE PRECISION NOT NULL,
    median_minutes      DOUBLE PRECISION NOT NULL,
    mad_lower           DOUBLE PRECISION NOT NULL,
    mad_upper           DOUBLE PRECISION NOT NULL,
    recent_report_count INT              NOT NULL,
    last_updated_utc    TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    PRIMARY KEY(store_id, day_of_week, hour_of_day)
);

CREATE INDEX IF NOT EXISTS idx_store_queue_state_last_updated ON store_queue_state(last_updated_utc DESC);

-- ─────────────────────────────────────────────
-- NAVIGATION
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS store_zones (
    store_id      INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    zone_code     VARCHAR(30)      NOT NULL,
    zone_name     VARCHAR(120)     NOT NULL,
    map_x         DOUBLE PRECISION NOT NULL,
    map_y         DOUBLE PRECISION NOT NULL,
    display_order INT              NOT NULL DEFAULT 99,
    PRIMARY KEY(store_id, zone_code)
);

-- ─────────────────────────────────────────────
-- AUTH
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS refresh_tokens (
    refresh_token_id       BIGSERIAL    PRIMARY KEY,
    -- user_id references AspNetUsers (managed by EF Identity)
    user_id                INT          NOT NULL,
    token_hash             VARCHAR(128) NOT NULL,
    expires_at             TIMESTAMPTZ  NOT NULL,
    created_at             TIMESTAMPTZ  NOT NULL,
    revoked_at             TIMESTAMPTZ,
    replaced_by_token_hash VARCHAR(128),
    UNIQUE(user_id, token_hash)
);

CREATE INDEX IF NOT EXISTS idx_refresh_tokens_hash ON refresh_tokens(token_hash);

COMMIT;
