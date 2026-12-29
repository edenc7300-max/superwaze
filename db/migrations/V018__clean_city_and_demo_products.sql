-- Clean imported store city garbage and purge demo-only products from saved lists.
-- The API also filters these cases at read/write time; this migration removes
-- stale rows already present in the database.

UPDATE stores
SET city = ''
WHERE city IS NOT NULL
  AND (
      btrim(city) = ''
      OR btrim(city) ~ '^[0-9]+$'
      OR char_length(btrim(city)) <= 1
  );

WITH demo_stores AS (
    SELECT store_id
    FROM stores
    WHERE branch_name LIKE '%דמו%' OR branch_name LIKE '%Pilot%'
),
demo_only_products AS (
    SELECT p.product_id
    FROM products p
    JOIN store_prices_latest sp ON sp.product_id = p.product_id
    GROUP BY p.product_id
    HAVING COUNT(*) > 0
       AND COUNT(*) FILTER (
           WHERE sp.store_id NOT IN (SELECT store_id FROM demo_stores)
       ) = 0
),
purge_products AS (
    SELECT product_id FROM demo_only_products
    UNION
    SELECT product_id FROM products WHERE barcode = '7290000000011'
)
DELETE FROM shopping_list_items
WHERE product_id IN (SELECT product_id FROM purge_products);

WITH demo_stores AS (
    SELECT store_id
    FROM stores
    WHERE branch_name LIKE '%דמו%' OR branch_name LIKE '%Pilot%'
),
demo_only_products AS (
    SELECT p.product_id
    FROM products p
    JOIN store_prices_latest sp ON sp.product_id = p.product_id
    GROUP BY p.product_id
    HAVING COUNT(*) > 0
       AND COUNT(*) FILTER (
           WHERE sp.store_id NOT IN (SELECT store_id FROM demo_stores)
       ) = 0
),
purge_products AS (
    SELECT product_id FROM demo_only_products
    UNION
    SELECT product_id FROM products WHERE barcode = '7290000000011'
)
DELETE FROM promotions
WHERE product_id IN (SELECT product_id FROM purge_products);

WITH demo_stores AS (
    SELECT store_id
    FROM stores
    WHERE branch_name LIKE '%דמו%' OR branch_name LIKE '%Pilot%'
),
demo_only_products AS (
    SELECT p.product_id
    FROM products p
    JOIN store_prices_latest sp ON sp.product_id = p.product_id
    GROUP BY p.product_id
    HAVING COUNT(*) > 0
       AND COUNT(*) FILTER (
           WHERE sp.store_id NOT IN (SELECT store_id FROM demo_stores)
       ) = 0
),
purge_products AS (
    SELECT product_id FROM demo_only_products
    UNION
    SELECT product_id FROM products WHERE barcode = '7290000000011'
)
DELETE FROM store_prices_latest
WHERE product_id IN (SELECT product_id FROM purge_products);

DELETE FROM products
WHERE barcode = '7290000000011';
