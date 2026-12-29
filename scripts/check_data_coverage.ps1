param(
    [string]$Chain = ""
)

$ErrorActionPreference = "Stop"
$container = "docker-postgres-1"
$chainFilter = $Chain.ToUpperInvariant()

Write-Host "=== Overall coverage ==="
docker exec $container psql -U postgres -d superwaze -c @"
SELECT
  (SELECT count(*) FROM store_chains) AS chains_total,
  (SELECT count(DISTINCT chain_id) FROM stores) AS chains_with_stores,
  (SELECT count(DISTINCT st.chain_id)
     FROM stores st JOIN store_prices_latest sp ON sp.store_id = st.store_id) AS chains_with_prices,
  (SELECT count(*) FROM stores) AS stores_total,
  (SELECT count(*) FROM stores WHERE branch_name LIKE '%דמו%' OR branch_name LIKE '%Pilot%') AS stores_demo,
  (SELECT count(DISTINCT store_id) FROM store_prices_latest) AS stores_with_prices,
  (SELECT count(*) FROM products) AS products_total,
  (SELECT count(DISTINCT product_id) FROM store_prices_latest) AS products_with_prices;
"@

Write-Host ""
Write-Host "=== Per-chain coverage ==="

if ($chainFilter) {
    docker exec $container psql -U postgres -d superwaze -c @"
SELECT c.chain_code,
       c.chain_name,
       count(DISTINCT st.store_id) AS stores,
       count(DISTINCT st.store_id) FILTER (WHERE sp.store_id IS NOT NULL) AS stores_priced,
       count(sp.product_id) AS price_rows
FROM store_chains c
LEFT JOIN stores st ON st.chain_id = c.chain_id
LEFT JOIN store_prices_latest sp ON sp.store_id = st.store_id
WHERE c.chain_code = '$chainFilter'
GROUP BY c.chain_code, c.chain_name
ORDER BY c.chain_code;
"@
} else {
    docker exec $container psql -U postgres -d superwaze -c @"
SELECT c.chain_code,
       left(c.chain_name, 24) AS chain,
       count(DISTINCT st.store_id) AS stores,
       count(DISTINCT st.store_id) FILTER (WHERE sp.store_id IS NOT NULL) AS stores_priced,
       count(sp.product_id) AS price_rows
FROM store_chains c
LEFT JOIN stores st ON st.chain_id = c.chain_id
LEFT JOIN store_prices_latest sp ON sp.store_id = st.store_id
GROUP BY c.chain_code, c.chain_name
ORDER BY stores_priced DESC, stores DESC, c.chain_code;
"@
}
