-- SuperWaze V004: Column fixes and remaining indexes
-- NOTE: Superseded by V001 for fresh installs.
-- This migration exists only for databases created with the original V001.
-- Safe to re-run — uses IF NOT EXISTS / ADD COLUMN IF NOT EXISTS.

-- Add missing product columns
ALTER TABLE products
    ADD COLUMN IF NOT EXISTS category_id  INT          REFERENCES categories(category_id),
    ADD COLUMN IF NOT EXISTS unit         VARCHAR(20)  NOT NULL DEFAULT 'unit',
    ADD COLUMN IF NOT EXISTS avg_pick_sec INT          NOT NULL DEFAULT 28,
    ADD COLUMN IF NOT EXISTS created_at   TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    ADD COLUMN IF NOT EXISTS updated_at   TIMESTAMPTZ  NOT NULL DEFAULT NOW();

-- Rename products.name → products.product_name if still old schema
DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_name = 'products' AND column_name = 'name'
    ) AND NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_name = 'products' AND column_name = 'product_name'
    ) THEN
        ALTER TABLE products RENAME COLUMN name TO product_name;
    END IF;
END;
$$;

-- Rename shopping_lists.name → shopping_lists.list_name if still old schema
DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_name = 'shopping_lists' AND column_name = 'name'
    ) AND NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_name = 'shopping_lists' AND column_name = 'list_name'
    ) THEN
        ALTER TABLE shopping_lists RENAME COLUMN name TO list_name;
    END IF;
END;
$$;

-- Add missing store columns
ALTER TABLE stores
    ADD COLUMN IF NOT EXISTS format_id   INT         REFERENCES store_formats(format_id),
    ADD COLUMN IF NOT EXISTS source      VARCHAR(30) NOT NULL DEFAULT 'seed',
    ADD COLUMN IF NOT EXISTS created_at  TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    ADD COLUMN IF NOT EXISTS updated_at  TIMESTAMPTZ NOT NULL DEFAULT NOW();

-- Add missing categories table
-- NOTE: zone_code and aisle_order are normalized by V005 into zone_catalog.
--       This definition is for databases that never ran the normalized schema.
CREATE TABLE IF NOT EXISTS categories (
    category_id   SERIAL       PRIMARY KEY,
    category_name VARCHAR(120) NOT NULL UNIQUE,
    zone_code     VARCHAR(30),       -- migrated to zone_id FK by V005
    aisle_order   INT          NOT NULL DEFAULT 99  -- migrated to zone_catalog by V005
);

-- Add missing pricing tables
CREATE TABLE IF NOT EXISTS store_price_changes (
    change_id  BIGSERIAL     PRIMARY KEY,
    store_id   INT           NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    product_id INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    old_price  NUMERIC(10,2),
    new_price  NUMERIC(10,2) NOT NULL,
    changed_at TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    run_id     VARCHAR(40)
);

CREATE TABLE IF NOT EXISTS store_prices_daily (
    day_date   DATE          NOT NULL,
    store_id   INT           NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    product_id INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    price      NUMERIC(10,2) NOT NULL,
    PRIMARY KEY(day_date, store_id, product_id)
);

-- Add missing refresh_tokens table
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

-- Remaining indexes
CREATE INDEX IF NOT EXISTS idx_price_changes_store_date ON store_price_changes(store_id, changed_at DESC);
CREATE INDEX IF NOT EXISTS idx_price_changes_product    ON store_price_changes(product_id, changed_at DESC);
CREATE INDEX IF NOT EXISTS idx_prices_daily_store       ON store_prices_daily(store_id, day_date DESC);
CREATE INDEX IF NOT EXISTS idx_refresh_tokens_hash      ON refresh_tokens(token_hash);
CREATE INDEX IF NOT EXISTS idx_shopping_lists_user      ON shopping_lists(user_id);
