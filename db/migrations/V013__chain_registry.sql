-- V013: chain registry — adds source_type, status, blocker_reason to store_chains,
--       inserts FRESHMARKET and DOR_ALON chains, and seeds initial status for all known chains.
--
-- NOTE: The running database is EF Core-managed (GeneratedAlwaysAsIdentity PK, no UNIQUE
--       constraint on chain_code). Use WHERE NOT EXISTS instead of ON CONFLICT.

BEGIN;

-- ── 1. New columns on store_chains ──────────────────────────────
ALTER TABLE store_chains
    ADD COLUMN IF NOT EXISTS source_type    VARCHAR(30),
    ADD COLUMN IF NOT EXISTS status         VARCHAR(20) NOT NULL DEFAULT 'unknown',
    ADD COLUMN IF NOT EXISTS blocker_reason TEXT;

-- ── 2. Missing chains ────────────────────────────────────────────
-- NOTE: Hebrew literals here require the file to be applied as UTF-8.
-- Use: psql -U postgres -d superwaze --set=client_encoding=UTF8 -f V013__chain_registry.sql
-- or pipe with: iconv -t utf-8 V013__chain_registry.sql | psql ...
INSERT INTO store_chains(chain_name, chain_code, chain_type)
SELECT U&'\05E4\05E8\05E9\05DE\05E8\05E7\05D8','FRESHMARKET','grocery'
WHERE NOT EXISTS (SELECT 1 FROM store_chains WHERE chain_code='FRESHMARKET');

INSERT INTO store_chains(chain_name, chain_code, chain_type)
SELECT U&'\05D3\05D5\05E8 \05D0\05DC\05D5\05DF','DOR_ALON','convenience'
WHERE NOT EXISTS (SELECT 1 FROM store_chains WHERE chain_code='DOR_ALON');

INSERT INTO store_formats(chain_id, format_code, format_name, description)
SELECT c.chain_id,'STANDARD',c.chain_name,'ברירת מחדל'
FROM store_chains c
WHERE c.chain_code IN ('FRESHMARKET','DOR_ALON')
  AND NOT EXISTS (
    SELECT 1 FROM store_formats f WHERE f.chain_id=c.chain_id AND f.format_code='STANDARD'
  );

-- ── 3. Seed source_type and status for every known chain ─────────

-- publishedprices.co.il chains (login = user=pass)
UPDATE store_chains SET source_type='publishedprices', status='supported'
WHERE chain_code IN ('YOCHANANOF','TIV_TAAM','OSHAR_AD','RAMI_LEVY');

-- Freshmarket, Keshet, DorAlon, StopMarket, SuperYuda — reachable but not yet imported
UPDATE store_chains SET source_type='publishedprices', status='partial'
WHERE chain_code IN ('FRESHMARKET','DOR_ALON','KESHEET_TEAMIM','STOP_MARKET','SUPER_YUDA');

-- Shufersal open Cerberus feed
UPDATE store_chains SET source_type='cerberus_open', status='supported'
WHERE chain_code = 'SHUFERSAL';

-- laibcatalog ASP.NET WebForms
UPDATE store_chains SET
    source_type='laibcatalog_webforms',
    status='partial',
    blocker_reason='File index is ASP.NET WebForms driven by __doPostBack + ViewState; direct directory listing returns 403. Importer (laibcatalog_import.py) implemented. Needs verification from Israeli network.'
WHERE chain_code IN ('VICTORY','MACHSANEI_HASHUK');

-- Carrefour group — JavaScript SPA
UPDATE store_chains SET
    source_type='carrefour_spa',
    status='partial',
    blocker_reason='prices.carrefour.co.il is a JavaScript SPA; file index loaded via internal XHR JSON API. Importer (carrefour_import.py) implemented. XHR endpoint must be confirmed via browser DevTools.'
WHERE chain_code = 'CARREFOUR';

-- Yeinot Bitan consolidated under Carrefour
UPDATE store_chains SET
    source_type='carrefour_spa',
    status='partial',
    blocker_reason='Yeinot Bitan stores absorbed by Carrefour Israel; covered under CARREFOUR source. Same SPA blocker applies.'
WHERE chain_code = 'YENOT_BITAN';

-- Hazi Hinam — publishedprices account name unknown
UPDATE store_chains SET
    source_type='publishedprices',
    status='blocked',
    blocker_reason='publishedprices account "HaziHinam" returns 0 files. Exact account name unknown; gov.il page returns 403 (anti-bot) from non-Israeli IPs. Next step: confirm account name from Israeli network.'
WHERE chain_code = 'HAZI_HINAM';

-- Remaining chains — no confirmed endpoint
UPDATE store_chains SET
    source_type='unknown',
    status='blocked',
    blocker_reason='No active transparency endpoint discovered. Check gov.il CPFTA page from Israeli network.'
WHERE chain_code IN ('AMPM','CITY_MARKET','YESH_HESED','NETIV_HESED','SHEFA_BIRKHAT',
                     'SALAH_DABAH','NITZAT','ANISE','SUPER_PHARM','BE')
  AND status = 'unknown';

COMMIT;
