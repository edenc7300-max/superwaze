# SuperWaze

מנוע השוואת מחירים עם חיזוי תורים חכם לסופרמרקטים בישראל.

## Quick Start

```bash
# 1. Start services (postgres + redis + api + frontend)
cd docker && docker compose up --build

# 2. Run migrations (first time)
psql -h localhost -U postgres superwaze -f db/migrations/V001__initial_schema.sql
psql -h localhost -U postgres superwaze -f db/migrations/V002__concurrent_indexes.sql
psql -h localhost -U postgres superwaze -f db/seed_all_chains_and_ashdod.sql
psql -h localhost -U postgres superwaze -f db/promotions_extension.sql

# 3. Access
# API:     http://localhost:5000/swagger  (dev only)
# Web:     http://localhost:3000
# Health:  http://localhost:5000/health
```

## Run Tests

```bash
cd backend && dotnet test SuperWaze.Api.Tests/
```

## ETL — Price Import (All Chains)

```bash
# Install ETL dependencies
pip install -r etl/requirements.txt

# Set DB connection
export SUPERWAZE_DB="postgresql://postgres:pass@localhost:5432/superwaze"

# Run all chains (discovers URLs automatically via transparency law)
python etl/import_all_chains.py

# Run single chain
python etl/import_all_chains.py --chain SHUFERSAL

# Dry run — discover URLs only, no import
python etl/import_all_chains.py --dry-run

# Scheduled via GitHub Actions: .github/workflows/nightly-etl.yml (04:00 IL, matrix)
```

## Environment Variables

| Variable | Required | Description |
|---|---|---|
| `SUPERWAZE_DB` | Yes (ETL) | PostgreSQL connection string for Python ETL |
| `SUPERWAZE_POSTGRES` | Yes (API) | PostgreSQL connection string for .NET API |
| `SUPERWAZE_JWT_KEY` | Yes (prod) | Min 32 chars |
| `SUPERWAZE_REDIS` | No | Falls back to in-memory cache |
| `GOOGLE_DISTANCE_MATRIX_KEY` | No | Falls back to Haversine formula |

## Security Notes

- Access tokens stored in `localStorage` (short-lived, 30min)
- Refresh tokens sent **only** as `HttpOnly` cookies — not readable by JavaScript
- CORS restricted to configured origins with GET/POST only
- Auth endpoints rate-limited: 5 requests/minute per IP
- All endpoints extract userId from JWT — no IDOR possible
- Swagger exposed in development only
