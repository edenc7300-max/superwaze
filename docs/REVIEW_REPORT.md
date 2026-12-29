# SuperWaze — Professional Review Report

_Israeli grocery price-comparison web app, benchmarked against CHP.co.il and Pricez.co.il._
_.NET 8 API + Next.js 14 + PostgreSQL + Redis (Docker). Updated 2026-06-19._

---

## 0. Latest changes (2026-06-19 — chain registry + new importers)

### New: Chain Registry & Data Coverage
- **DB migration V013**: added `source_type`, `status`, `blocker_reason` to `store_chains`; inserted FRESHMARKET + DOR_ALON; seeded all 25 chains with accurate status.
- **`GET /api/chains`** (public, no auth): returns live-computed stats per chain — stores, products, prices, promotions counts + last import time + status + blocker reason.
- **`/coverage` page**: Hebrew RTL table of all 25 chains sorted by price count, with colored status badges (פעיל/חלקי/חסום), source type labels, count columns, last-import dates, and expandable blocker reasons. Added to bottom nav ("כיסוי 📊").

### New ETL importers
- **`etl/laibcatalog_import.py`**: drives the ASP.NET WebForms postback on `laibcatalog.co.il` to discover and download PriceFull/StoresFull/PromoFull files for **Victory** (chain_id `7290696200003`) and **Machsanei HaShuk** (chain_id `7290058108879`). Handles ViewState extraction, chain dropdown postback, file link parsing, multi-pattern download, store-code→store_id mapping.
- **`etl/carrefour_import.py`**: probes `prices.carrefour.co.il` SPA for common Cerberus XHR endpoints (`/file/json/dir`, `/api/files`, etc.). Falls back to HTML link scraping. Reports a clear blocker with next-step instructions if no endpoint is found.
- **`etl/publishedprices_import.py`**: ACCOUNTS map expanded with `freshmarket` (confirmed 271 files).
- **`etl/chains_config.json`**: fully rewritten to reflect current (2026-06-19) portal reachability for all chains.

### New docs
- **`docs/COMMERCIAL_READINESS_REPORT.md`**: comprehensive gap analysis vs. CHP/Pricez, covering data coverage, ETL scheduling, product data quality, API robustness, frontend UX, auth/security, prod infrastructure, travel-time model, legal, and pre-launch checklist.
- **`docs/DATA_COVERAGE_REPORT.md`**: updated with new importers, coverage page, blockers (machine-readable JSON), how-to-run instructions.

### Verification (post-update)
- All 4 Docker containers healthy. `GET /api/chains` → 25 chains, 5 supported, correct live counts. All frontend routes 200 (`/`, `/predict`, `/coverage`, `/product/2284`). No 5xx.

---

## 1. What was improved vs. CHP/Pricez

**Matched CHP's product page** (benchmark: the `7290004131074` Tnuva-milk page):
- Product title, barcode, unit/size, brand (when available).
- City selector.
- Branch price table with **chain · branch · address · promotion · price · updated** (CHP columns: רשת / שם החנות / כתובת / מבצע / מחיר / אושר עד).
- **Price gap in ₪ and %** ("פער בין היקר לזול: ₪1.25 (20%)") — CHP shows only %.
- Sorted cheapest→expensive, cheapest row highlighted.

**Exceeded CHP/Pricez:**
- Explicit **cheapest / average / most-expensive** stat cards (CHP doesn't surface average/cheapest separately).
- **By-chain price summary**.
- **"From ₪X" + store count** shown inline in search results (price-aware autocomplete).
- The unique **basket comparison**: full-basket cost across stores + a weighted recommendation that factors **travel, in-store time, and queue** — neither CHP nor Pricez does this. Each store card explains *why* it's recommended and shows covered/missing items with per-line prices.
- Add-to-list **with quantity** from the product page; full quantity controls in the list.

## 1a. Basket-comparison card — final redesign (2026-06-19)
The store result card on the comparison page (`app/predict/page.tsx`, `StoreCardComponent`) was rebuilt for a professional, CHP/Pricez-grade feel:
- **RTL hierarchy**: badges + "מומלץ עבורך" sentence → store info (chain · branch, "city · נמצאו X מתוך Y") top-right → **one dominant price box** `סל קניות · לתשלום בקופה` (₪, 2xl bold, fully right-aligned, no scattered values) → 3-metric grid (נסיעה · תור · עלות משוקללת "כולל זמן ונסיעה").
- **No duplicate totals**: a single labeled register price; the weighted cost appears once as a clearly-labeled secondary metric. The expanded view shows the itemized subtotal only as the table's own total.
- **Cleaner expanded details**: a bordered **table** with header (`מוצר · כמות × יח׳ · סה״כ`), per-item barcode/unit + promo line, left-aligned price columns, and a clear `סה״כ סל` row; plus an **"איך חישבנו את העלות המשוקללת"** breakdown (סל + דלק + שווי-זמן = משוקלל) and a time breakdown, so every number is explained.
- **Readability**: contrast ladder `slate-300 / slate-400 / slate-500` replacing over-dim text; bold section titles.
- **Responsive**: mobile = single column; `sm+` = **two-column grid** inside a widened shell (new `AppShell wide` → `max-w-5xl`); the controls form stays at `max-w-2xl` so it isn't stretched. Skeletons match the grid.
- API logic unchanged. Frontend rebuilt → *Compiled successfully*; routes 200; `verify_api.sh` 11/11.

Files touched for the redesign: `app/predict/page.tsx`, `components/layout/AppShell.tsx`.

## 2. Endpoints added / changed
| Method | Route | Change |
|---|---|---|
| GET | `/api/products/{id}/prices?city=&limit=` | **NEW** — min/avg/max, **gap ₪ & %**, cheapest store, by-chain, per-store table incl. **address, promotion, update-date**; demo excluded |
| GET | `/api/products/search` | Excludes demo-only products; **prefix-relevance ranking**; returns **minPrice + storeCount** per result |
| DELETE | `/api/shopping-list/{listId}/items` | **NEW** — clear list (owner-scoped) |
| POST | `/api/predict` | Demo excluded; returns `coveredCount/missingCount/items[]/missingItems[]` |
| GET | `/api/stores`, `/api/stores/cities` | Demo excluded |

## 3. Pages added / changed
- **NEW** `app/product/[id]/page.tsx` — full product comparison page (title/barcode/unit/brand, city filter, stat cards, gap, by-chain, CHP-style store table, add-with-quantity, "compare full basket" CTA).
- `app/page.tsx` (shopping list / home) — value-prop headline, price-aware search, **popular-search chips**, quantity steppers (+/−), edit/remove/**clear list**, estimated-basket card, product links.
- `app/predict/page.tsx` — value-prop explainer, **"why recommended"**, basket-as-headline vs labeled weighted cost, per-item breakdown, missing items, savings banner, city selector, empty/error states.
- `app/profile/page.tsx` — preferred-city selector.

## 4. Files changed
**Backend**: `Controllers/ProductsController.cs`, `Controllers/ShoppingListController.cs`, `Controllers/StoresController.cs`, `Services/RecommendationService.cs`, `Dtos/Dtos.cs`, `Domain/AppUser.cs`.
**Frontend**: `app/page.tsx`, `app/predict/page.tsx`, `app/product/[id]/page.tsx` (new), `app/profile/page.tsx`, `lib/api.ts`, `types/api.ts`, `state/listStore.ts`.
**Ops**: `scripts/verify_api.sh`, `docs/REVIEW_REPORT.md`, `db/backups/mutable_backup_*.sql`, `db/migrations/V012__remove_ashdod_defaults.sql`.

## 5. Database changes
- V012 migration: `preferred_city` default `'אשדוד'` → `''` (applied). No data deleted. Demo data retained but excluded everywhere by code.

## 6. Verification results (all green, post-rebuild)
- Docker build: **api + frontend built OK**, all containers healthy.
- `bash scripts/verify_api.sh` → **11/11 passed**: health, register/login, barcode `7290004131074`, demo-product exclusion, product-prices endpoint, quantity update, predict (new fields, basket>0, **0 demo**), city filter, product-prices city+unit, clear-list, **no 5xx**.
- Frontend serves `/`, `/predict`, `/product/2284` → all **200**.
- Confirmed: gap ₪1.25/20.5% on milk; address "סולל בונה 2"; promotions render on product 5499 ("1+1 קורנפלקס…").

## 7. Data coverage (honest audit) — NOW MULTI-CHAIN (2026-06-19)
- **5 chains with real prices**: שופרסל (421 stores), טיב טעם (53), יוחננוף (45), אושר עד (23), רמי לוי (3). **545 real stores, ~3.63M price rows, 77,020 products priced, ~1.57M active promotions, 116 cities.**
- Cross-chain comparison verified by barcode **7290004131074** (5 chains). Product page shows a by-chain breakdown; basket comparison surfaces multiple chains per city (e.g., Ashdod = 4 chains).
- Source: central portal **`url.publishedprices.co.il`** (login: user=password=account name) via new `etl/publishedprices_import.py`, plus Shufersal's open feed. See `docs/DATA_COVERAGE_REPORT.md` for the full per-chain audit, reachability, and next steps for Victory/Carrefour (portal-gated) and others.
- The legacy per-chain domains in the `food-and-dining-master` ZIP are dead; the modern source is the central portal. gov.il regulations page is anti-bot-blocked (403) from this host.
- **Manufacturer/brand**: populated for only 82 products — Shufersal's PriceFull feed ships an **empty `ManufacturerName`** (verified 0/6547), so the brand is genuinely unavailable from source; the UI hides the brand when absent rather than faking it.
- **Price update date**: not provided by the captured feed (0 rows) — the "עודכן" column hides gracefully; no false freshness claims.

## 8. What still prevents a real commercial launch
1. **Single chain.** Real data is Shufersal-only; a commercial product needs Rami Levy, Victory, Yochananof, Carrefour, etc. Requires reaching each chain's transparency feed (geo-restricted/blocked here).
2. **Missing brand & category** for most products (source feed lacks them) — limits filtering/branding polish.
3. **No price-freshness timestamps** from the captured feed.
4. **Travel/queue model** uses heuristics + user home coordinates; production needs real routing (Google/Waze) and richer queue data.
5. Demo rows still physically present in DB (excluded by code) — should be removed in a clean production seed.
6. No product images (CHP/Pricez show them); not in the transparency feeds.

## 9. How to run
```bash
cd "C:/Users/eden adebil/Desktop/superwaze_v20"
docker compose -f docker/docker-compose.yml up --build -d
# API http://localhost:5000  ·  Frontend http://localhost:3000
bash scripts/verify_api.sh          # 11/11 expected
```

## 10. Browser click-path to test
1. Open **http://localhost:3000**, register/login.
2. Home: type **חלב** — results show **"מ-₪X · N סניפים"**; or type barcode **7290004131074**.
3. Tap a result name → **product page**: brand/unit, **city filter**, cheapest/avg/max + **gap ₪ & %**, by-chain, store table (chain·branch·address·promo·price), set **quantity** → **הוסף לרשימה**.
4. Tap **"השווה סל קניות מלא"** (or bottom-nav השוואה) → add a couple more products first via search.
5. List (🛒): adjust quantity with **+/−**, remove an item, **רוקן רשימה**; see **estimated basket**.
6. Comparison (🏪): pick a city (or all), **חשב המלצה** → store cards ranked; best card shows **"מומלץ עבורך"**; expand **עוד פרטים** for per-item prices + missing items + time breakdown. Confirm **no (דמו) stores**.
7. Profile (👤): set preferred city.

## 11. Honest remaining gaps (summary)
- Effectively a **single-chain (Shufersal) nationwide** comparison today; multi-chain is architecturally ready but blocked by external feed access.
- Brand, category, product images, and price-freshness are limited by source-data availability.
- Travel/queue is a reasonable heuristic, not production routing.
