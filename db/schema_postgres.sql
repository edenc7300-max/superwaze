-- SuperWaze — Authoritative Schema (post V005 normalization fixes)
-- Run on a fresh database: psql -d superwaze -f db/schema_postgres.sql
-- For existing databases use the migration chain: V001 → V005

BEGIN;

-- ─────────────────────────────────────────────
-- VEHICLE TYPES (3NF fix — reference table)
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS vehicle_types (
    vehicle_type_id       INT              PRIMARY KEY,
    vehicle_name          VARCHAR(60)      NOT NULL,
    default_l_per_100km   DOUBLE PRECISION NOT NULL DEFAULT 0,
    default_kwh_per_km    DOUBLE PRECISION NOT NULL DEFAULT 0,
    fuel_type             VARCHAR(10)      NOT NULL DEFAULT 'gas'
);

INSERT INTO vehicle_types VALUES
    (0, 'רכב קטן',         6.5,  0.0,  'gas'),
    (1, 'רכב בינוני',      8.2,  0.0,  'gas'),
    (2, 'SUV',             11.0, 0.0,  'gas'),
    (3, 'חשמלי',           0.0,  0.19, 'electric'),
    (4, 'היברידי',         5.5,  0.0,  'gas'),
    (5, 'הליכה / אופניים', 0.0,  0.0,  'none')
ON CONFLICT (vehicle_type_id) DO NOTHING;

-- ─────────────────────────────────────────────
-- STORE METADATA
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS store_chains (
    chain_id            SERIAL       PRIMARY KEY,
    chain_name          VARCHAR(120) NOT NULL UNIQUE,
    chain_code          VARCHAR(40)  NOT NULL UNIQUE,
    chain_type          VARCHAR(20)  NOT NULL DEFAULT 'grocery',
    last_etl_success_at TIMESTAMPTZ,                  -- V010: stale data detection
    last_etl_item_count INT,                           -- V010: items imported in last run
    created_at          TIMESTAMPTZ  NOT NULL DEFAULT NOW()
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
-- ZONE CATALOG (3NF fix — extracted from categories)
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS zone_catalog (
    zone_code   VARCHAR(30)  PRIMARY KEY,
    zone_name   VARCHAR(120) NOT NULL,
    aisle_order INT          NOT NULL DEFAULT 99
);

-- ─────────────────────────────────────────────
-- PRODUCT CATALOG
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS categories (
    category_id   SERIAL       PRIMARY KEY,
    category_name VARCHAR(120) NOT NULL UNIQUE,
    zone_id       VARCHAR(30)  REFERENCES zone_catalog(zone_code)
);

CREATE INDEX IF NOT EXISTS idx_categories_zone ON categories(zone_id);

CREATE TABLE IF NOT EXISTS products (
    product_id       SERIAL       PRIMARY KEY,
    barcode          VARCHAR(50)  NOT NULL UNIQUE,
    product_name     VARCHAR(260) NOT NULL,
    manufacturer     VARCHAR(200),                        -- V010: ManufacturerName from XML
    category_id      INT          REFERENCES categories(category_id),
    is_weighted      BOOLEAN      NOT NULL DEFAULT FALSE,
    is_private_label BOOLEAN      NOT NULL DEFAULT FALSE, -- V010: barcode starts with 2
    unit             VARCHAR(20)  NOT NULL DEFAULT 'unit',
    avg_pick_sec     INT          NOT NULL DEFAULT 28,
    created_at       TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    updated_at       TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_products_manufacturer ON products(manufacturer) WHERE manufacturer IS NOT NULL;

-- ─────────────────────────────────────────────
-- PRICING
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS store_prices_latest (
    store_id            INT           NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    product_id          INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    price               NUMERIC(10,2) NOT NULL,
    unit_price          NUMERIC(10,2),              -- V010: UnitOfMeasurePrice (per kg/liter)
    price_update_date   DATE,                       -- V010: PriceUpdateDate from XML feed
    updated_at          TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    PRIMARY KEY(store_id, product_id)
);

CREATE INDEX IF NOT EXISTS idx_prices_latest_updated ON store_prices_latest(updated_at);
CREATE INDEX IF NOT EXISTS idx_prices_latest_update_date ON store_prices_latest(price_update_date) WHERE price_update_date IS NOT NULL;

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
    user_id    INT          NOT NULL,
    list_name  VARCHAR(120) NOT NULL,
    created_at TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_shopping_lists_user ON shopping_lists(user_id);

CREATE TABLE IF NOT EXISTS shopping_list_items (
    item_id    SERIAL           PRIMARY KEY,
    list_id    INT              NOT NULL REFERENCES shopping_lists(list_id) ON DELETE CASCADE,
    product_id INT              NOT NULL REFERENCES products(product_id),
    quantity   DOUBLE PRECISION NOT NULL DEFAULT 1.0,
    CONSTRAINT uq_list_product UNIQUE (list_id, product_id),
    item_status VARCHAR(20) NOT NULL DEFAULT 'pending'
        CHECK (item_status IN ('pending', 'checked', 'not_found'))  -- V009
);

CREATE INDEX IF NOT EXISTS idx_shopping_list_items_list ON shopping_list_items(list_id);

-- ─────────────────────────────────────────────
-- QUEUE DATA
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS queue_reports (
    report_id        SERIAL           PRIMARY KEY,
    store_id         INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    user_id          INT,
    wait_level       INT              NOT NULL,
    actual_wait_min  DOUBLE PRECISION,
    reported_at      TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    effective_at_utc TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    source           INT              NOT NULL DEFAULT 0,
    CONSTRAINT chk_wait_level_consistent CHECK (
        actual_wait_min IS NULL
        OR (actual_wait_min <= 0  AND wait_level = 0)
        OR (actual_wait_min <= 5  AND wait_level = 1)
        OR (actual_wait_min <= 15 AND wait_level = 2)
        OR (actual_wait_min > 15  AND wait_level = 3)
    )
);

CREATE INDEX IF NOT EXISTS idx_queue_reports_store_effective ON queue_reports(store_id, effective_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_queue_reports_reported_at     ON queue_reports(store_id, reported_at DESC);

-- ─────────────────────────────────────────────
-- QUEUE STATS (merged store_hourly_stats + store_queue_state)
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS store_queue_stats (
    store_id            INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    day_of_week         INT              NOT NULL CHECK (day_of_week BETWEEN 0 AND 6),
    hour_of_day         INT              NOT NULL CHECK (hour_of_day BETWEEN 0 AND 23),
    avg_wait_minutes    DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    report_count        INT              NOT NULL DEFAULT 0,
    mean_minutes        DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    median_minutes      DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    mad_lower           DOUBLE PRECISION NOT NULL DEFAULT 0.0,
    mad_upper           DOUBLE PRECISION NOT NULL DEFAULT 8.0,
    recent_report_count INT              NOT NULL DEFAULT 0,
    last_updated_utc    TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    PRIMARY KEY (store_id, day_of_week, hour_of_day)
);

CREATE INDEX IF NOT EXISTS idx_store_queue_stats_updated ON store_queue_stats(last_updated_utc DESC);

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
    user_id                INT          NOT NULL,
    token_hash             VARCHAR(128) NOT NULL,
    expires_at             TIMESTAMPTZ  NOT NULL,
    created_at             TIMESTAMPTZ  NOT NULL,
    revoked_at             TIMESTAMPTZ,
    replaced_by_token_hash VARCHAR(128),
    UNIQUE(user_id, token_hash)
);

CREATE INDEX IF NOT EXISTS idx_refresh_tokens_hash ON refresh_tokens(token_hash);

-- NOTE: FKs from shopping_lists.user_id and refresh_tokens.user_id
-- to AspNetUsers are added by V005 after EF Identity creates the table.

-- ─────────────────────────────────────────────
-- PROMOTIONS (Promo Engine — V006)
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS promotions (
    promo_id         BIGSERIAL        PRIMARY KEY,
    store_id         INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    barcode          VARCHAR(50),
    product_id       INT              REFERENCES products(product_id),
    -- Canonical type: PRICE_CUT | MULTI_BUY | BUY_GET | PCT_OFF | OTHER
    promo_type       VARCHAR(30)      NOT NULL DEFAULT 'OTHER',
    description      TEXT,
    start_date       DATE,
    end_date         DATE,
    -- Structured promo fields (engine uses these — no raw_json parsing at runtime)
    min_qty          INT              NOT NULL DEFAULT 1,   -- min units to trigger promo
    max_qty          INT,                                   -- NULL = unlimited
    discount_pct     NUMERIC(7,2),                         -- e.g. 20.00 = 20% off
    discounted_price NUMERIC(10,2),                        -- fixed unit price after discount
    reward_qty       INT,                                   -- free units in buy-N-get-M
    is_member_only   BOOLEAN          NOT NULL DEFAULT FALSE,
    is_active        BOOLEAN          NOT NULL DEFAULT TRUE,
    raw_json         JSONB,                                 -- original XML payload
    updated_at       TIMESTAMPTZ      NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_promotions_store   ON promotions(store_id);
CREATE INDEX IF NOT EXISTS idx_promotions_product ON promotions(product_id);
CREATE INDEX IF NOT EXISTS idx_promotions_active
    ON promotions(store_id, product_id, is_active, start_date, end_date)
    WHERE is_active = TRUE;

-- ─────────────────────────────────────────────
-- STOCHASTIC MODEL (V008)
-- ─────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS user_store_visits (
    visit_id          BIGSERIAL       PRIMARY KEY,
    user_id           INT             REFERENCES asp_net_users(id) ON DELETE SET NULL,
    store_id          INT             NOT NULL REFERENCES stores(store_id),
    entered_at        TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    exited_at         TIMESTAMPTZ,
    cart_mode         BOOLEAN         NOT NULL DEFAULT FALSE,
    entry_lat         DOUBLE PRECISION,
    entry_lon         DOUBLE PRECISION,
    exit_lat          DOUBLE PRECISION,
    exit_lon          DOUBLE PRECISION,
    total_minutes     DOUBLE PRECISION,
    calibration_count          INT             NOT NULL DEFAULT 0,
    heading_to_checkout_at     TIMESTAMPTZ                            -- V009: כוונת קופה
);

CREATE TABLE IF NOT EXISTS checkout_events (
    event_id          BIGSERIAL       PRIMARY KEY,
    visit_id          BIGINT          NOT NULL REFERENCES user_store_visits(visit_id),
    store_id          INT             NOT NULL REFERENCES stores(store_id),
    lat               DOUBLE PRECISION,
    lon               DOUBLE PRECISION,
    norm_x            DOUBLE PRECISION,
    norm_y            DOUBLE PRECISION,
    standing_seconds  INT             NOT NULL,
    checkout_type     VARCHAR(20),
    actual_wait_min   DOUBLE PRECISION,
    day_of_week       SMALLINT        NOT NULL,
    hour_of_day       SMALLINT        NOT NULL,
    confirmed_by_user BOOLEAN         NOT NULL DEFAULT TRUE,
    reported_at       TIMESTAMPTZ     NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS checkout_lanes (
    lane_id           SERIAL          PRIMARY KEY,
    store_id          INT             NOT NULL REFERENCES stores(store_id),
    lane_type         VARCHAR(20),
    centroid_x        DOUBLE PRECISION NOT NULL,
    centroid_y        DOUBLE PRECISION NOT NULL,
    std_x             DOUBLE PRECISION NOT NULL DEFAULT 0.05,
    std_y             DOUBLE PRECISION NOT NULL DEFAULT 0.05,
    avg_wait_min      DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    sample_count      INT             NOT NULL DEFAULT 0,
    activity_prior    JSONB,
    is_active         BOOLEAN         NOT NULL DEFAULT TRUE,
    last_updated      TIMESTAMPTZ     NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_checkout_events_store ON checkout_events(store_id, day_of_week, hour_of_day);
CREATE INDEX IF NOT EXISTS idx_checkout_events_location ON checkout_events(store_id, norm_x, norm_y);
CREATE INDEX IF NOT EXISTS idx_checkout_lanes_store ON checkout_lanes(store_id, is_active);
CREATE INDEX IF NOT EXISTS idx_visits_store ON user_store_visits(store_id, entered_at DESC);

COMMIT;
