-- V017: Prevent PromoFull imports from failing on oversized discount values.
-- Some official feeds publish unexpected numeric values in percent-like fields.

BEGIN;

ALTER TABLE promotions
    ALTER COLUMN discount_pct TYPE NUMERIC(7,2);

COMMIT;
