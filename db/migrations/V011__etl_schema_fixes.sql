-- V011: ETL Schema Fixes — Unique indexes required for ON CONFLICT upserts
-- Applied 2026-06-18. Safe to run on any database (IF NOT EXISTS).
--
-- Why needed:
--   The ETL scripts use ON CONFLICT(barcode) and ON CONFLICT(chain_id, branch_code)
--   but EF Core migrations did not create these unique indexes. Without them,
--   import_pricesfull_stream.py and import_storesfull_stream.py raise:
--   "there is no unique or exclusion constraint matching the ON CONFLICT specification"

CREATE UNIQUE INDEX IF NOT EXISTS idx_products_barcode
    ON products(barcode);

CREATE UNIQUE INDEX IF NOT EXISTS idx_stores_chain_branch
    ON stores(chain_id, branch_code);
