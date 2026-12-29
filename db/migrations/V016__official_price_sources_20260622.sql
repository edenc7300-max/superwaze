-- V016: Official CPFTA price-source registry update.
-- Based on the gov.il retailer links page updated 2026-06-22.

BEGIN;

ALTER TABLE store_chains
    ADD COLUMN IF NOT EXISTS source_type    VARCHAR(30),
    ADD COLUMN IF NOT EXISTS status         VARCHAR(20) NOT NULL DEFAULT 'unknown',
    ADD COLUMN IF NOT EXISTS blocker_reason TEXT;

INSERT INTO store_chains(chain_name, chain_code, chain_type)
SELECT v.chain_name, v.chain_code, v.chain_type
FROM (VALUES
    ('Good Pharm', 'GOOD_PHARM', 'pharmacy'),
    ('King Store', 'KING_STORE', 'grocery'),
    ('Maayan 2000', 'MAAYAN_2000', 'grocery'),
    ('Zol VeBegadol', 'ZOL_VEBEGADOL', 'grocery'),
    ('Super Sapir', 'SUPER_SAPIR', 'grocery'),
    ('Shuk HaYir', 'SHUK_HAYIR', 'grocery'),
    ('Shefa Birkat Hashem', 'SHEFA_BIRKAT_HASHEM', 'grocery'),
    ('City Market Kiryat Gat', 'CITY_MARKET_KIRYAT_GAT', 'grocery'),
    ('KT Shivuk', 'KT_SHIVUK', 'grocery'),
    ('Super Bareket', 'SUPER_BAREKET', 'grocery'),
    ('H.Cohen', 'HCOHEN', 'grocery'),
    ('Wolt', 'WOLT', 'grocery'),
    ('Yellow', 'YELLOW', 'convenience'),
    ('Salah Dabah', 'SALAH_DABAH', 'grocery')
) AS v(chain_name, chain_code, chain_type)
WHERE NOT EXISTS (
    SELECT 1 FROM store_chains c WHERE c.chain_code = v.chain_code
);

INSERT INTO store_formats(chain_id, format_code, format_name, description)
SELECT c.chain_id, 'STANDARD', c.chain_name, 'Default'
FROM store_chains c
WHERE c.chain_code IN (
    'GOOD_PHARM', 'KING_STORE', 'MAAYAN_2000', 'ZOL_VEBEGADOL',
    'SUPER_SAPIR', 'SHUK_HAYIR', 'SHEFA_BIRKAT_HASHEM',
    'CITY_MARKET_KIRYAT_GAT', 'KT_SHIVUK', 'SUPER_BAREKET',
    'YELLOW', 'SALAH_DABAH', 'STOP_MARKET', 'SUPER_YUDA', 'HCOHEN', 'WOLT'
)
  AND NOT EXISTS (
    SELECT 1 FROM store_formats f
    WHERE f.chain_id = c.chain_id AND f.format_code = 'STANDARD'
);

UPDATE store_chains SET
    source_type = 'binaprojects',
    status = 'supported',
    blocker_reason = NULL
WHERE chain_code IN (
    'GOOD_PHARM', 'KING_STORE', 'MAAYAN_2000', 'ZOL_VEBEGADOL',
    'SUPER_SAPIR', 'SHUK_HAYIR', 'SHEFA_BIRKAT_HASHEM',
    'CITY_MARKET_KIRYAT_GAT', 'KT_SHIVUK', 'SUPER_BAREKET'
);

UPDATE store_chains SET source_type = 'publishedprices', status = 'supported', blocker_reason = NULL
WHERE chain_code IN ('STOP_MARKET', 'SUPER_YUDA', 'SALAH_DABAH', 'YELLOW');

UPDATE store_chains SET source_type = 'direct_links', status = 'supported', blocker_reason = NULL
WHERE chain_code IN ('HAZI_HINAM', 'SUPER_PHARM', 'WOLT');

UPDATE store_chains SET source_type = 'laibcatalog_webforms', status = 'supported', blocker_reason = NULL
WHERE chain_code IN ('VICTORY', 'MACHSANEI_HASHUK', 'HCOHEN');

UPDATE store_chains SET
    source_type = 'carrefour_spa',
    status = 'partial',
    blocker_reason = 'Endpoint discovery resolved; import requires a valid SUPERWAZE_DB connection string.'
WHERE chain_code IN ('CARREFOUR', 'YENOT_BITAN');

UPDATE store_chains SET
    source_type = 'unknown',
    status = 'blocked',
    blocker_reason = 'AM:PM is not listed as an independent retailer endpoint on the official CPFTA page updated 2026-06-22.'
WHERE chain_code = 'AMPM';

COMMIT;
