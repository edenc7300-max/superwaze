-- V014: user clubs (personalized discounts) + pg_trgm for Hebrew suggest
-- Safe to re-run (IF NOT EXISTS / CREATE EXTENSION IF NOT EXISTS).

BEGIN;

-- ── 1. pg_trgm — trigram similarity for Hebrew name search ──────
CREATE EXTENSION IF NOT EXISTS pg_trgm;

-- GIN trigram index on product_name — powers /api/products/suggest
CREATE INDEX IF NOT EXISTS idx_products_name_trgm
    ON products USING GIN (product_name gin_trgm_ops);

-- Also index manufacturer for suggest
CREATE INDEX IF NOT EXISTS idx_products_mfr_trgm
    ON products USING GIN (manufacturer gin_trgm_ops)
    WHERE manufacturer IS NOT NULL;

-- ── 2. apply_clubs_discounts flag on AspNetUsers ────────────────
-- Stores whether the user wants clubs discounts applied in basket comparison.
-- Note: EF Core Identity tables keep PascalCase names even with snake_case convention.
ALTER TABLE "AspNetUsers"
    ADD COLUMN IF NOT EXISTS apply_clubs_discounts BOOLEAN NOT NULL DEFAULT FALSE;

-- ── 3. user_clubs table ──────────────────────────────────────────
CREATE TABLE IF NOT EXISTS user_clubs (
    club_id              SERIAL          PRIMARY KEY,
    user_id              INT             NOT NULL,  -- FK to asp_net_users
    chain_id             INT             REFERENCES store_chains(chain_id),  -- NULL = applies to all chains
    club_name            VARCHAR(120)    NOT NULL,
    discount_pct         NUMERIC(5,2),              -- e.g. 5.00 = 5% off entire basket for this chain
    discount_fixed       NUMERIC(10,2),             -- flat ₪ off basket (alternative to %)
    min_basket_amount    NUMERIC(10,2),             -- minimum basket before discount applies
    discount_source      VARCHAR(20)     NOT NULL DEFAULT 'user_defined',
        -- 'user_defined'  = user entered manually, no official verification
        -- 'admin'         = entered by SuperWaze admin from chain's known terms
        -- 'official'      = parsed from official feed (future — feeds don't include this yet)
    notes                TEXT,           -- user-facing note ("נכון ל-2026, עלול להשתנות")
    is_active            BOOLEAN         NOT NULL DEFAULT TRUE,
    valid_from           DATE,
    valid_to             DATE,
    created_at           TIMESTAMPTZ     NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_user_clubs_user ON user_clubs(user_id);
CREATE INDEX IF NOT EXISTS idx_user_clubs_chain ON user_clubs(chain_id) WHERE chain_id IS NOT NULL;

-- ── 4. Categories index for catalog filtering ────────────────────
-- Fast category-based filtering for the catalog endpoint.
CREATE INDEX IF NOT EXISTS idx_store_prices_product
    ON store_prices_latest(product_id);

-- Composite index: filter by chain + barcode in catalog
CREATE INDEX IF NOT EXISTS idx_stores_chain_active
    ON stores(chain_id, is_active)
    WHERE is_active = TRUE;

COMMIT;
