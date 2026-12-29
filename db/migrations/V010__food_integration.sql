-- V010: אינטגרציה עם food-and-dining — שדות חסרים מה-XML
-- מקור: chain-feeds.md + parse_price_xml.py + SKILL.md

-- ── products: שדות שחוק השקיפות מחייב אבל לא נשמרו ──

ALTER TABLE products
    ADD COLUMN IF NOT EXISTS manufacturer      VARCHAR(200),
    ADD COLUMN IF NOT EXISTS is_private_label   BOOLEAN NOT NULL DEFAULT FALSE;

COMMENT ON COLUMN products.manufacturer IS 'ManufacturerName/ManuName from XML feed. Used for fuzzy cross-chain matching.';
COMMENT ON COLUMN products.is_private_label IS 'TRUE if barcode starts with 2 (chain-internal code, not EAN-13 standard).';

-- Index for manufacturer-based matching
CREATE INDEX IF NOT EXISTS idx_products_manufacturer ON products(manufacturer) WHERE manufacturer IS NOT NULL;

-- ── store_prices_latest: מחיר ליחידה + תאריך עדכון מהרשת ──

ALTER TABLE store_prices_latest
    ADD COLUMN IF NOT EXISTS unit_price          NUMERIC(10,2),
    ADD COLUMN IF NOT EXISTS price_update_date   DATE;

COMMENT ON COLUMN store_prices_latest.unit_price IS 'UnitOfMeasurePrice from XML — price per kg/liter for comparison.';
COMMENT ON COLUMN store_prices_latest.price_update_date IS 'PriceUpdateDate from XML — detects stale data (chain did not refresh).';

-- Index for stale data detection: find stores with old price data
CREATE INDEX IF NOT EXISTS idx_prices_latest_update_date
    ON store_prices_latest(price_update_date)
    WHERE price_update_date IS NOT NULL;

-- ── store_chains: last successful ETL timestamp ──

ALTER TABLE store_chains
    ADD COLUMN IF NOT EXISTS last_etl_success_at  TIMESTAMPTZ,
    ADD COLUMN IF NOT EXISTS last_etl_item_count  INT;

COMMENT ON COLUMN store_chains.last_etl_success_at IS 'Timestamp of last successful ETL run. Alert if > 48 hours ago.';
