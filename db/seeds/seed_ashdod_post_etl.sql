-- Post-ETL seed for Ashdod: city code normalization + navigation zones
-- Safe to re-run (UPDATE is idempotent; INSERT uses ON CONFLICT DO NOTHING)
-- Run AFTER Shufersal StoresFull ETL (import_storesfull_stream.py)

BEGIN;

-- 1. Normalize Shufersal CBS city code '70' to Hebrew name 'אשדוד'
--    Shufersal StoresFull XML uses numeric CBS codes; the backend filters by city name.
UPDATE stores
SET city = 'אשדוד'
WHERE city = '70'
  AND chain_id = (SELECT chain_id FROM store_chains WHERE chain_code = 'SHUFERSAL');

-- 2. Set approximate coordinates for Ashdod stores imported without lat/lng
--    (Ashdod city center: 31.80°N, 34.65°E)
UPDATE stores
SET latitude = 31.80, longitude = 34.65
WHERE city = 'אשדוד'
  AND latitude IS NULL
  AND is_active = TRUE;

-- 3. Seed navigation zones for all active Ashdod stores
--    ON CONFLICT DO NOTHING — safe to re-run; existing zone data is never overwritten
INSERT INTO store_zones(store_id, zone_code, zone_name, map_x, map_y, display_order)
SELECT s.store_id, z.zone_code, z.zone_name, z.map_x, z.map_y, z.display_order
FROM stores s
CROSS JOIN (VALUES
  ('ENTRANCE', 'כניסה',         0.0,  0.0,  1),
  ('PRODUCE',  'ירקות/פירות',  10.0, 10.0,  2),
  ('DAIRY',    'מוצרי חלב',    20.0, 10.0,  3),
  ('DRY',      'יבש/מדפים',    20.0, 25.0,  4),
  ('BEVERAGES','שתייה',         50.0, 25.0,  5),
  ('WEIGHT',   'שקילה',         85.0, 40.0,  6),
  ('CASHIER',  'קופה',          95.0,  0.0, 99)
) AS z(zone_code, zone_name, map_x, map_y, display_order)
WHERE s.city = 'אשדוד' AND s.is_active = TRUE
ON CONFLICT (store_id, zone_code) DO NOTHING;

COMMIT;
