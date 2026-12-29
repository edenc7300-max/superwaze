BEGIN;
-- chains
INSERT INTO store_chains(chain_name, chain_code, chain_type) VALUES
('רמי לוי','RAMI_LEVY','grocery'),
('קרפור','CARREFOUR','grocery'),
('יינות ביתן','YENOT_BITAN','grocery'),
('ויקטורי','VICTORY','grocery'),
('יוחננוף','YOCHANANOF','grocery'),
('אושר עד','OSHAR_AD','grocery'),
('מחסני השוק','MACHSANEI_HASHUK','grocery'),
('טיב טעם','TIV_TAAM','grocery'),
('חצי חינם','HAZI_HINAM','grocery'),
('קשת טעמים','KESHEET_TEAMIM','grocery'),
('סטופ מרקט','STOP_MARKET','convenience'),
('יש חסד','YESH_HESED','grocery'),
('נתיב החסד','NETIV_HESED','grocery'),
('שפע ברכת השם','SHEFA_BIRKHAT','grocery'),
('AM:PM','AMPM','convenience'),
('סופר יודה','SUPER_YUDA','convenience'),
('סיטי מרקט','CITY_MARKET','convenience'),
('סלאח דבאח ובניו','SALAH_DABAH','grocery'),
('ניצת הדובדבן','NITZAT','natural'),
('אניס','ANISE','natural'),
('סופר-פארם','SUPER_PHARM','pharmacy'),
('Be','BE','pharmacy'),
('שופרסל','SHUFERSAL','grocery')
ON CONFLICT (chain_code) DO NOTHING;

-- default format
INSERT INTO store_formats(chain_id, format_code, format_name, description)
SELECT chain_id,'STANDARD',chain_name,'ברירת מחדל' FROM store_chains
ON CONFLICT (chain_id, format_code) DO NOTHING;

-- Carrefour formats
INSERT INTO store_formats(chain_id, format_code, format_name, description)
SELECT c.chain_id, v.code, v.name, v.desc
FROM store_chains c
JOIN (VALUES
 ('HYPER','Carrefour Hyper','סניף ענק/היפר'),
 ('MARKET','Carrefour Market','סניף בינוני/שכונתי'),
 ('CITY','Carrefour City','עירוני קטן/מהיר')
) v(code,name,desc) ON true
WHERE c.chain_code='CARREFOUR'
ON CONFLICT (chain_id, format_code) DO NOTHING;

-- Shufersal formats
INSERT INTO store_formats(chain_id, format_code, format_name, description)
SELECT c.chain_id, v.code, v.name, v.desc
FROM store_chains c
JOIN (VALUES
 ('DEAL','שופרסל דיל','דיסקאונט/גדול'),
 ('SHELI','שופרסל שלי','שכונתי'),
 ('EXPRESS','שופרסל אקספרס','קטן ומהיר')
) v(code,name,desc) ON true
WHERE c.chain_code='SHUFERSAL'
ON CONFLICT (chain_id, format_code) DO NOTHING;

-- Ashdod 10 stores (pilot store_id=1)
INSERT INTO stores(store_id, chain_id, format_id, branch_name, city, address, branch_code, latitude, longitude, is_active)
SELECT 1, c.chain_id,
       (SELECT format_id FROM store_formats f WHERE f.chain_id=c.chain_id AND f.format_code='STANDARD' LIMIT 1),
       'רמי לוי אשדוד - מרכז (Pilot)','אשדוד','אשדוד (דמו)','RAMI-ASHDOD-001',31.8000,34.6500,TRUE
FROM store_chains c WHERE c.chain_code='RAMI_LEVY'
ON CONFLICT (store_id) DO NOTHING;

INSERT INTO stores(chain_id, format_id, branch_name, city, address, branch_code, latitude, longitude, is_active)
SELECT c.chain_id,
       (SELECT format_id FROM store_formats f WHERE f.chain_id=c.chain_id AND f.format_code=x.format_code LIMIT 1),
       x.branch_name,'אשדוד','אשדוד (דמו)',x.branch_code,x.lat,x.lng,TRUE
FROM (VALUES
  ('SHUFERSAL','DEAL','שופרסל דיל אשדוד (דמו)','SHUF-ASH-01',31.7960,34.6530),
  ('SHUFERSAL','SHELI','שופרסל שלי אשדוד (דמו)','SHUF-ASH-02',31.8050,34.6400),
  ('VICTORY','STANDARD','ויקטורי אשדוד ביג (דמו)','VIC-ASH-01',31.7900,34.6600),
  ('VICTORY','STANDARD','ויקטורי אשדוד מרינה (דמו)','VIC-ASH-02',31.8130,34.6480),
  ('YOCHANANOF','STANDARD','יוחננוף אשדוד תעשייה (דמו)','YOH-ASH-01',31.8200,34.6700),
  ('CARREFOUR','MARKET','קרפור מרקט אשדוד (דמו)','CAR-ASH-01',31.7990,34.6450),
  ('CARREFOUR','CITY','קרפור סיטי אשדוד (דמו)','CAR-ASH-02',31.7870,34.6750),
  ('OSHAR_AD','STANDARD','אושר עד אשדוד (דמו)','OSH-ASH-01',31.8080,34.6300),
  ('RAMI_LEVY','STANDARD','רמי לוי אשדוד דרום (דמו)','RAMI-ASH-02',31.7760,34.6550)
) x(chain_code, format_code, branch_name, branch_code, lat, lng)
JOIN store_chains c ON c.chain_code=x.chain_code
ON CONFLICT (chain_id, branch_code) DO NOTHING;

SELECT setval(pg_get_serial_sequence('stores','store_id'), (SELECT MAX(store_id) FROM stores));

-- zones for pilot
INSERT INTO store_zones(store_id, zone_code, zone_name, map_x, map_y, display_order) VALUES
(1,'ENTRANCE','כניסה',0,0,1),
(1,'PRODUCE','ירקות/פירות',10,10,2),
(1,'DAIRY','מוצרי חלב',20,10,3),
(1,'DRY','יבש/מדפים',20,25,4),
(1,'BEVERAGES','שתייה',50,25,5),
(1,'WEIGHT','שקילה',85,40,6),
(1,'CASHIER','קופה',95,0,99)
ON CONFLICT (store_id, zone_code) DO NOTHING;

-- First ensure zone_catalog entries exist (V005 3NF fix)
INSERT INTO zone_catalog(zone_code, zone_name, aisle_order) VALUES
('PRODUCE',   'ירקות ופירות', 1),
('DAIRY',     'מוצרי חלב',   2),
('DRY',       'יבש ומדפים',  3),
('BEVERAGES', 'שתייה',       4),
('WEIGHT',    'שקילה',       99)
ON CONFLICT (zone_code) DO NOTHING;

-- categories now reference zone_catalog via zone_id (3NF fix: removed zone_code + aisle_order)
INSERT INTO categories(category_name, zone_id) VALUES
('ירקות ופירות','PRODUCE'),
('מוצרי חלב','DAIRY'),
('יבש ומדפים','DRY'),
('שתייה','BEVERAGES'),
('שקילה','WEIGHT')
ON CONFLICT (category_name) DO NOTHING;

INSERT INTO products(barcode, product_name, category_id, is_weighted, unit, avg_pick_sec) VALUES
('7290000000035','עגבניות (ק"ג)',(SELECT category_id FROM categories WHERE category_name='ירקות ופירות'),TRUE,'kg',55),
('7290000000066','גזר (ק"ג)',(SELECT category_id FROM categories WHERE category_name='ירקות ופירות'),TRUE,'kg',45),
('7290000000011','חלב 3% 1L',(SELECT category_id FROM categories WHERE category_name='מוצרי חלב'),FALSE,'unit',22),
('7290000000042','אורז 1 ק"ג',(SELECT category_id FROM categories WHERE category_name='יבש ומדפים'),FALSE,'unit',18)
ON CONFLICT (barcode) DO UPDATE SET product_name=EXCLUDED.product_name,category_id=EXCLUDED.category_id,is_weighted=EXCLUDED.is_weighted,unit=EXCLUDED.unit,avg_pick_sec=EXCLUDED.avg_pick_sec;

-- Note: shopping_lists require a real user_id from AspNetUsers.
-- Demo lists should be created after registering a user via POST /api/auth/register.
-- The seed data below only covers stores, chains, products, and prices.

INSERT INTO store_prices_latest(store_id, product_id, price, updated_at)
SELECT s.store_id, p.product_id,
CASE WHEN s.store_id=1 THEN
  CASE p.barcode WHEN '7290000000035' THEN 7.90 WHEN '7290000000066' THEN 4.90 WHEN '7290000000011' THEN 6.90 WHEN '7290000000042' THEN 5.50 END
ELSE
  CASE p.barcode WHEN '7290000000035' THEN 8.40 WHEN '7290000000066' THEN 5.30 WHEN '7290000000011' THEN 7.40 WHEN '7290000000042' THEN 6.10 END
END::numeric(10,2), NOW()
FROM stores s CROSS JOIN products p
WHERE s.city='אשדוד'
ON CONFLICT (store_id, product_id) DO UPDATE SET price=EXCLUDED.price, updated_at=NOW();

COMMIT;