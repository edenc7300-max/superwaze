# SuperWaze — Site Review for Claude Code

**Reviewer:** Claude Code (via agent-browser, live walkthrough of localhost:3000)
**Date:** 2026-06-25
**Method:** Real browser actions — logged in, searched, built a list, ran the comparison engine, toured catalog + profile. Cross-checked findings against the live Postgres DB.

This report is an actionable backlog. Items are prioritized **P0 (correctness/UX blocker) → P1 (quality) → P2 (feature parity with CHP)**. Each item says *what*, *where* (file/area if known), and *why*.

---

## ✅ What works well (keep)
- **Auth** — register + login function; session persists the shopping list.
- **Product search** — fast, returns real prices ("מ-₪X · N סניפים"); demo stores correctly excluded after the earlier fix.
- **Shopping list** — add, quantity ±, status, remove, "סל משוער" cheapest-total. Maps cleanly to the analysis class diagram (`רשימת_קניות`/`פריט_ברשימה`/`מוצר`).
- **/predict (NetCost engine)** — the standout. Returns **1,013 stores across ≥4 chains** for a 1-item basket, each card showing basket price, **travel time**, **queue estimate**, and **weighted NetCost**. This *exceeds* CHP (CHP has no travel/queue).
- **Catalog** — search + filters (chain, city, price min/max, "promo only") + skeleton loading.
- **Profile** — NetCost personalization (transport mode, buying pace, ₪/hour, fuel ₪/L, preferred city). Clean.

---

## 🔴 P0 — correctness / UX blockers

### P0-1. Garbage values in every city dropdown
`/predict`, `/catalog`, and `/profile` city selectors list non-cities: **"0", "7000", "7300", "9600"** mixed among real cities.
- **Why:** city list is built from `DISTINCT stores.city`, which contains dirty feed values (codes/blanks).
- **Fix:** clean the city source — either a curated city list, or filter `stores.city` to Hebrew-letter values (`city ~ '[א-ת]'` and length > 1) at the API that feeds the dropdowns. Also worth a one-off `UPDATE` to null/repair the bad `stores.city` rows.

### P0-2. Demo product still reachable in lists
A demo product **"חלב 3% 1L" (barcode `7290000000011`)** persists in the test user's list and shows **"אין מחיר בסניף"**. Search was fixed to hide demo, but the product row still exists and can sit in saved lists.
- **Fix:** purge demo/seed products from `products` (those priced only in `(דמו)`/`Pilot` stores), or exclude them everywhere (list view + basket) the way search already does. Add a guard so demo data can't leak into user lists.

### P0-3. Empty-basket /predict gives no feedback
Running "חשב המלצה" with an empty list silently routes back to home — no "add products first" message.
- **Where:** `/predict` page + `RecommendationService` throws `DomainValidationException("Shopping list is empty.")` but the UI swallows it.
- **Fix:** surface a clear inline message/toast.

---

## 🟠 P1 — quality

### P1-1. Login URL stays `/login` after success
After a successful login the app shell (list + bottom nav) renders, but `location.href` remains `/login`. Confusing and can break deep-links/back-button.
- **Fix:** redirect/replace route to `/` on auth success (client router push).

### P1-2. Duplicate / generic product listings
Search shows near-duplicate generic entries, e.g. **"חלב מרוכז"** twice (138 vs 576 stores) and a one-off **"חלב 1ליטר" (barcode `5414661000616`, foreign EAN) in a single store**. Hurts result quality.
- **Fix:** product canonicalization/de-dup by normalized name+size, or rank/merge by barcode authority; consider hiding ultra-sparse (1-store, foreign-barcode) listings or grouping them.

### P1-3. `price_update_date` is NULL everywhere
Can't show users how fresh a price is (CHP shows this).
- **Where:** ETL importers don't populate `store_prices_latest.price_update_date` from the feed's `PriceUpdateDate`.
- **Fix:** capture and store it; surface "עודכן לפני X" in the UI.

### P1-4. Silent zero-import in ETL (being fixed via Codex)
Importers reported `ok=1` while importing 0 stores/prices (e.g. SUPER_YUDA, all BinaProjects chains). Codex已 hardened `publishedprices_import.py` to fail loudly; **the BinaProjects importer (`etl/binaprojects_import.py`) still imports 0 for all 10 chains** and needs a fix (discovery/endpoint/mapping). Tracked in `AI_HANDOFF.md`.

---

## 🟡 P2 — feature parity with CHP (chp.co.il) and product maturity

### P2-1. Automated daily refresh (biggest gap)
ETL is run manually. CHP refreshes daily. There's `docs/scheduler_cron.md` but no running scheduler.
- **Fix:** schedule the ETL (cron / container scheduler) to refresh all supported chains daily; record run status.

### P2-2. Data coverage to CHP level
Currently 13–18 chains priced of 25 supported (mass import in progress). Close the BinaProjects cluster + SUPER_YUDA to reach ~22–25 chains. AMPM appears genuinely unavailable.

### P2-3. Map + GPS "near me"
City filter + travel time exist, but no store **map** and no true **GPS/address + radius** selection. CHP has location-based selection.

### P2-4. Per-product price comparison view
Comparison is basket-centric. CHP also offers a single-product price comparison across chains. Add a product page showing its price per chain/branch.

### P2-5. Price history / trends
No historical price view. `store_price_changes` / `store_prices_daily` tables exist — surface trends.

### P2-6. Performance validation at full scale
~10M price rows and growing. Validate `/predict` basket comparison latency across all stores at full data; confirm indexes (V002 concurrent indexes) cover the hot paths; consider pagination/caching of result cards (1,013 cards is a lot to render).

---

## Suggested order of attack
1. **P0-1, P0-2, P0-3** — quick correctness/UX wins, visible immediately.
2. **P1-4 + P2-2** — finish data coverage (BinaProjects fix) → the core value prop.
3. **P2-1** — automated refresh → turns a demo into a living product.
4. **P1-1, P1-2, P1-3** — polish.
5. **P2-3..P2-6** — feature parity + scale.

*(Generated from a live agent-browser walkthrough. Screenshots saved on Desktop: `review_01_list.png`, `review_02_catalog.png`, `review_03_profile.png`, plus earlier `superwaze_*` shots.)*
