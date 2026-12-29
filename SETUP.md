# SuperWaze — Run From Zero

All commands below run from the **project root**:
```
/mnt/c/Users/eden adebil/Desktop/superwaze_v20
```
Do not `cd` into subdirectories between steps. Each path below is relative to the project root.

---

## Prerequisites

| Tool | Version | Notes |
|------|---------|-------|
| Docker Desktop | latest | must be running |
| Python 3.11+ | 3.11 or 3.12 | for ETL scripts |
| curl | any | for downloading price feeds |

---

## Step 1 — Start Docker services

```bash
docker compose -f docker/docker-compose.yml up --build -d
```

Wait until all containers are healthy (~60 seconds):
```bash
docker compose -f docker/docker-compose.yml ps
```

Expected output — all four containers `healthy` or `running`:
```
docker-api-1        Up (healthy)
docker-frontend-1   Up
docker-postgres-1   Up (healthy)
docker-redis-1      Up (healthy)
```

> The API applies migrations V001–V010 automatically on first start via EF Core.
> Wait for `docker-api-1` to show `healthy` before proceeding.

---

## Step 2 — Apply V011 migration (unique indexes for ETL)

Run this **once** after the API is healthy. It is idempotent (`IF NOT EXISTS`).

```bash
docker exec -i docker-postgres-1 psql -U postgres -d superwaze \
  < db/migrations/V011__etl_schema_fixes.sql
```

Expected output:
```
CREATE INDEX
CREATE INDEX
```

---

## Step 3 — Base seed (chains + 10 demo Ashdod stores)

```bash
docker exec -i docker-postgres-1 psql -U postgres -d superwaze \
  < db/seed_all_chains_and_ashdod.sql
```

Expected output ends with:
```
COMMIT
```

---

## Step 4 — Python virtual environment

Create a local `.venv` inside `etl/`. Do **not** use global pip.

```bash
python3 -m venv etl/.venv
source etl/.venv/bin/activate       # Linux / WSL2 / macOS
# Windows (PowerShell): etl\.venv\Scripts\Activate.ps1

pip install -r etl/requirements.txt
```

Keep this shell session active (venv activated) for steps 5–7.

---

## Step 5 — Import Shufersal stores (StoresFull)

Fetches and imports all ~421 Shufersal store records into the `stores` table.
The Shufersal SAS token in the URL is valid for ~30 minutes — complete steps 5–7 without delay.

```bash
export SUPERWAZE_DB="postgresql://postgres:postgres@localhost:5432/superwaze"

STORES_URL=$(python etl/fetch_transparency_urls.py --chain SHUFERSAL 2>/dev/null \
  | python -c "import sys,json; print(json.load(sys.stdin)[0]['stores_url'])")

curl -fsSL "$STORES_URL" -o etl/tmp_stores.gz

python etl/import_storesfull_stream.py \
  --chain_code SHUFERSAL \
  --file etl/tmp_stores.gz \
  --batch 2000

rm -f etl/tmp_stores.gz
```

Expected output ends with:
```
✅ StoresFull imported: chain_code=SHUFERSAL rows=421
```

---

## Step 6 — Import Shufersal prices for Ashdod stores (PriceFull)

Fetches a fresh URL, downloads the price file once, and imports prices for each
active Ashdod Shufersal store. ~6,200 products × 15 stores.

```bash
python etl/import_ashdod_prices.py
```

Expected output ends with:
```
✅ Done: 15/15 stores imported
```

---

## Step 7 — Post-ETL seed (city codes + navigation zones)

Normalizes Shufersal city codes and seeds navigation zones for all Ashdod stores.
Safe to re-run (`ON CONFLICT DO NOTHING`).

```bash
docker exec -i docker-postgres-1 psql -U postgres -d superwaze \
  < db/seeds/seed_ashdod_post_etl.sql
```

Expected output ends with:
```
COMMIT
```

---

## Step 8 — Verify database counts

```bash
docker exec docker-postgres-1 psql -U postgres -d superwaze -c "
SELECT 'products'         AS tbl, count(*) AS n FROM products
UNION ALL
SELECT 'stores_ashdod',            count(*) FROM stores WHERE city='אשדוד'
UNION ALL
SELECT 'price_rows',               count(*) FROM store_prices_latest
UNION ALL
SELECT 'promotions',               count(*) FROM promotions
UNION ALL
SELECT 'stores_with_zones',        count(DISTINCT store_id) FROM store_zones
ORDER BY tbl;
"
```

Expected after full ETL:

| tbl | n |
|-----|---|
| price_rows | 90,000+ |
| products | 6,000+ |
| promotions | 0 (not yet imported — known gap) |
| stores_ashdod | 23+ |
| stores_with_zones | 23+ |

---

## Step 9 — Verify API

```bash
# Health
curl -s http://localhost:5000/health

# Register a test user
curl -s -X POST http://localhost:5000/api/auth/register \
  -H "Content-Type: application/json" \
  -d '{"email":"demo@test.il","password":"Test1234!","displayName":"Demo"}' \
  | python3 -m json.tool

# Save the token from the response, then test product search:
# TOKEN="<accessToken from above>"
# curl -s "http://localhost:5000/api/products/search?q=חלב" \
#   -H "Authorization: Bearer $TOKEN"
```

Product searches that must return results:
`חלב` `לחם` `ביצים` `גבינה` `קפה` `אורז` `שמן` `סוכר`

---

## Working URLs

| Service | URL |
|---------|-----|
| Frontend | http://localhost:3000 |
| API | http://localhost:5000 |
| API health | http://localhost:5000/health |

---

## Refreshing prices (daily)

Shufersal updates prices overnight. To refresh:

```bash
source etl/.venv/bin/activate
export SUPERWAZE_DB="postgresql://postgres:postgres@localhost:5432/superwaze"
python etl/import_ashdod_prices.py
```

---

## File reference

| File | Purpose |
|------|---------|
| `docker/docker-compose.yml` | Full stack (postgres + redis + api + frontend) |
| `db/migrations/V011__etl_schema_fixes.sql` | Unique indexes required for ETL upserts |
| `db/seed_all_chains_and_ashdod.sql` | Demo chains + 10 Ashdod stores |
| `db/seeds/seed_ashdod_post_etl.sql` | City code fix + navigation zones (run after ETL) |
| `etl/fetch_transparency_urls.py` | Discovers daily Shufersal feed URLs |
| `etl/import_storesfull_stream.py` | Imports StoresFull XML → stores table |
| `etl/import_pricesfull_stream.py` | Imports PriceFull XML → products + prices |
| `etl/import_ashdod_prices.py` | Targeted: Ashdod stores only (fast, ~10 min) |
| `etl/import_all_chains.py` | Full orchestrator — all chains (slow, WSL2-limited) |
| `etl/requirements.txt` | Python dependencies |

---

## Known gaps

| Gap | Detail |
|-----|--------|
| **Promotions** | `promotions` table is empty. `import_promosfull_stream.py` exists but was not run. PromoEngine returns ₪0 savings until imported. |
| **Other chains** | Rami Levy, Victory, Yochananof, Osher Ad DNS does not resolve from WSL2/Windows. Their stores have demo-seed prices only. |
| **Store coordinates** | Shufersal stores imported without lat/lng got Ashdod city-center coordinates (31.80°N, 34.65°E). Travel-time estimates are approximate. |
| **Navigation floor plans** | All stores share the same 7-zone template. Real floor plan mapping would require per-store zone data. |
