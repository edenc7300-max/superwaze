# SuperWaze — Overnight Autonomous Fix Report

Agent: Claude (Opus 4.8) driving the real site via `agent-browser`, backend via Docker, DB via read-only SQL.
Mode: safe autonomous loop. **Not a git repository → no commits possible** (diffs shown as before/after snippets).
Started: 2026-06-26 (overnight session).

Mission: make SuperWaze trustworthy/usable — product search, list comparison, missing prices,
partial-basket totals, Hebrew RTL, /predict usability.

Safety: no file/folder deletion, no DB writes, no schema/ETL/Docker-infra changes, read-only SELECT only,
preserve Hebrew UTF-8 / GPS / working routes, no large refactors, no fake prices.

---

## Iteration 1 — /predict ranked partial baskets as "best" ✅ FIXED & VERIFIED

- **Issue:** "מומלץ עבורך" (recommended) was a store covering only **1 of 7** items (רמי לוי אסתר המלכה, ₪25.90) — its single-item price posed as the basket total.
- **Why a user leaves:** the whole comparison is untrustworthy; the "cheapest" store is the emptiest.
- **Root cause:** `RecommendationService.PredictAsync` sorted purely by `NetCost`/`BasketCost`, which only sums *covered* items, so partial baskets sort artificially low. Badges picked absolute cheapest regardless of coverage.
- **Files changed:** `backend/SuperWaze.Api/Services/RecommendationService.cs` (sort block ~L321-352).
  - Sort → `OrderByDescending(CoveredCount).ThenBy(metric)`; badges computed only among max-coverage stores.
- **Build/test:** API image built (0 errors). Test suite 91 passed / 8 failed — all 8 pre-existing & unrelated (GMM stochastic clustering, queue hourly-stats needing seed data, checkout-timestamp integration tests). Recorded as known failures.
- **Browser verification (TA, 7-item basket):** coverage order now `3×31 → 2×16 → 1×10` (strictly descending). "מומלץ עבורך" = אושר עד תל אביב (3/7). No 1/7 store badged. ✅
- **Remaining risk:** none for this change.

## Iteration 2 — partial-basket total looked like a full basket ✅ FIXED & VERIFIED

- **Issue:** card showed "סל קניות · לתשלום בקופה" + "₪45.30" even at 3/7 coverage.
- **Why a user leaves:** implies "this is what you pay for the whole list" when 4 items have no price.
- **Root cause:** frontend always rendered the "לתשלום בקופה" label regardless of `missingCount`.
- **Files changed:** `frontend/app/predict/page.tsx` (card header ~L333 + expanded total row ~L399).
  - When `missingCount>0`: label "סה״כ ידוע · X מתוך Y מוצרים" + note "הסכום חלקי — ל-N מוצרים אין מחיר בסניף זה"; expanded total "סה״כ ידוע (X מתוך Y)". Full basket keeps "לתשלום בקופה".
- **Build:** frontend image built (exit 0).
- **Browser verification:** recommended card now shows "סה״כ ידוע · 3 מתוך 7 מוצרים" + honest partial note. ✅
- **Remaining risk:** none.

## Investigation (read-only) — why the TA 7-item basket caps at 3/7

- **167 TA stores.** Per-item TA coverage: קפה 119, חלב 94, קוטג' 73, שמן 23, לחם 10, ביצים(barcode 909090) **0**, אורז(barcode 16012) **0**.
- Recommended store אושר עד תל אביב (id 1074) has **6,965 price rows** (NOT low-coverage). It sells eggs/rice/bread/oil — under **different barcodes** than the basket's items.
- "לחם אחיד פרוס" exists as **12 productIds/12 barcodes**; the picked one is in 163 stores but **669 stores carry some version**.
- **Conclusion — two causes (not missing imports, not store mapping):**
  - **C (structural): exact-barcode matching.** Same product under many barcodes/SKUs across chains → a store selling it under another barcode counts as "missing". (Deferred — needs your approval; do NOT implement unification yet.)
  - **A (immediate): weak product selection / search-ranking bug.** Search returns rare junk-barcode products for common terms (ביצים→909090, אורז→16012). → fixed in Iteration 3.

## Iteration 3 — search returns rare/junk-barcode products for common terms ✅ FIXED & VERIFIED

- **Issue:** "ביצים" top result = junk barcode 909090 (7 stores), "אורז" = 16012 (20 stores). Limit-dependent (limit=1 worse than limit=5).
- **Why a user leaves:** they add a product almost no store stocks → comparison shows "no price" everywhere.
- **Root cause (2 parts):**
  1. candidate pool = `Take(limit*8)` ordered by shortest name; small limits (autocomplete) build a pool that excludes high-coverage canonical products.
  2. ranking was pure coverage-first, so a high-coverage but off-topic product (chocolate "כיף כף חלב" for "חלב") could win.
- **Files changed:** `backend/SuperWaze.Api/Controllers/ProductsController.cs`
  - Added `const int CandidatePoolSize = 400;` (limit-independent pool); `Search`/`Suggest` `Take(...)` → `Take(CandidatePoolSize)`.
  - Added `MatchTier()` relevance helper (Hebrew head-noun = name starts-with term); result ordering now `MatchTier DESC → StoreCount DESC → ScoreProduct → name length`. No exact-name tier (avoids rare 2-store generics winning).
- **Build/test:** API rebuilt 3× (each exit 0). 
- **Verification — top-1 per staple (autocomplete path), all relevant + high coverage, zero junk:**
  - חלב → חלב בקרטון 3% שומן 1 ל' (1552) · ביצים → ביצים חופש 12 L (494) · לחם → לחם בסגנון בריוש (871)
  - קוטג → קוטג' 5% בעלז (1521) · אורז → אורז פרסי קלאסי (1397) · שמן → שמן קוקוס 330 (540) · קפה → קפה טורקי (1516)
- **Coverage impact (the headline result): TA 7-staple basket 3/7 → 6/7.**
  - Distribution after fix: 6/7=1 store, 5/7=19, 4/7=37, 1/7=1. Browser-confirmed recommended = קרפור סיטי תל ברוך **6/7**, labeled "סה״כ ידוע · 6 מתוך 7".
- **Remaining risk:** לחם→brioche and שמן→coconut are valid high-coverage products but not the most "canonical" staple; a user wanting plain bread/canola types more words. Acceptable; could refine later with category weighting (not now).

---

## Iteration 4 — mojibake Hebrew in backend fallback strings ✅ FIXED & VERIFIED

- **Issue:** category label rendered as `׳›׳׳׳™` (garbage) in the shopping list; default list name & checkout message also mojibake.
- **Why a user leaves:** garbled Hebrew destroys trust instantly.
- **Root cause:** hardcoded mojibake string literals in `ShoppingListController.cs` (UTF-8 Hebrew once misread as cp1255).
- **Files changed:** `backend/SuperWaze.Api/Controllers/ShoppingListController.cs` — 4 **rendered** literals only (left mojibake `//` comments untouched per "UI strings only"):
  - L47 default list name → "הרשימה שלי"; L74 & L347 category fallback → "כללי"; L279 checkout message → "בדרך לקופה! נעדכן אותך על זמן ההמתנה".
- **Build:** API rebuilt (exit 0). **Verified:** API now returns category code points U+05DB/05DC/05DC/05D9 = "כללי".
- **Frontend mojibake scan:** clean — no garbled rendered strings remain (predict page was fixed earlier this session).
- **Remaining risk:** none.

### Multi-basket coverage check (after search fix, city = תל אביב-יפו)
| Basket | Items | Max coverage | Recommended |
|---|---|---|---|
| A original | חלב,ביצים,לחם,קוטג',אורז,שמן,קפה | **6/7** (1 store; 5/7×19, 4/7×37) | קרפור סיטי תל ברוך 6/7 |
| B dairy+veg | חלב,לחם,גבינה,עגבניות,מלפפונים | **5/5** (3 stores full; 4/5×30) | 5/5 |
| C cheap staples | סוכר,קמח,מלח,אורז,פסטה,שמן,טונה | **6/7** (33 stores; 5/7×17) | 6/7, missing only שמן קוקוס |

Soft spot: "שמן" alone → "שמן קוקוס" (540 stores) is the highest-coverage *prefix* match because canola/olive oils are barcode-fragmented (each variant <540). Acceptable; user can type "שמן קנולה". Recorded for the deferred product-unification work.

## Iteration 5 — browser route sweep + auth/session check ✅ (observation, no risky edits)

- Routes `/ /login /catalog /predict /profile` all return **200**, **no JS page errors** on any route.
- `/catalog` renders cleanly (search, price filters). `/predict` works end-to-end with all fixes (58 stores, coverage-descending, honest totals).
- **Auth is secure & reload-safe:** session uses an httpOnly `sw_refresh` cookie (secure, samesite=strict). A page reload re-obtains the access token via the cookie and stays logged in — **no refresh-logout bug**. (Earlier "logouts" in testing were agent-browser context resets between command batches, not an app bug.)
- **Minor finding (reported, not fixed — auth-adjacent):** a *logged-out* visitor to `/` sees a "שגיאה בטעינת רשימות" error toast instead of a clean login prompt (home calls the lists API, gets 401, surfaces it as an error). Low impact; recommend suppressing the toast on 401 in the home page later.

## Iteration 6 — /predict cold-start (~12s) "האתר תקוע" ✅ FIXED & VERIFIED

- **Issue:** the FIRST /predict after an API (re)start took ~12s (EF Core query-plan compilation + JIT); warm requests were ~1s. The first real user hit the 12s — matching the "תקוע/stuck" reports.
- **Root cause:** EF compiles each query shape on first execution; the predict path has ~10 query shapes, all compiling on the first request.
- **Files changed (additive, reversible):**
  - NEW `backend/SuperWaze.Api/Services/StartupWarmupService.cs` — fire-and-forget `IHostedService` that runs the /predict & /products-search query shapes once at boot with dummy non-matching params (read-only; try/catch; never blocks startup).
  - `backend/SuperWaze.Api/Program.cs` — one line: `AddHostedService<StartupWarmupService>()`.
- **Build:** API rebuilt (exit 0). Log confirms "Startup warmup completed — predict/search query plans compiled." on each boot, no errors.
- **Verification (after warmup completes): first predict 0.76s (was ~12s), warm 0.27s.** If a user races the warmup (first ~3s post-boot): ~5.9s — still ~half the old cold cost.
- **Remaining risk:** none for data/correctness. Residual ~5.9s window exists only if a request arrives before warmup finishes (~3s); fully closing it would need a self-HTTP warmup (MVC/serialization JIT) — deferred as not clearly safe.

## DEFERRED (needs your approval — risky per safety rules, NOT edited)

### City dropdown duplicates (e.g. "תל אביב-יפו" / "תל אביב - יפו" / "תל אביב" / "תל-אביב")
- **Why deferred:** `GetCities` groups by exact `City`; `nearest-city` returns a raw `City`; `/predict`, `/catalog`, `/stores` all filter `s.City == city` (exact). Merging variants in the dropdown WITHOUT coordinating all of these would either (a) drop the merged-away stores from results (coverage regression — the opposite of the mission) or (b) make GPS→city return a city not present in the dropdown (breaks selection). Both violate your safety rules.
- **Safe plan for approval:** add a `CanonicalCity(string)` normalizer (collapse whitespace + spaces-around-dash; optionally map "תל אביב"⇄"תל אביב-יפו" via a small explicit alias list). Then: GetCities returns one canonical display per group (sum counts, keep highest-count spelling); `/predict`+`/catalog`+`/stores` match `variantsOf(selected).Contains(s.City)`; `nearest-city` returns the canonical name. Touches 1 helper + 4 call sites; needs careful verification that coverage is preserved per city. ~1 focused session with you watching.

### Product unification / barcode-family matching (cause C from the investigation)
- Same product under many barcodes (e.g. "לחם אחיד פרוס" = 12 barcodes; canola oil fragmented). Unifying would lift coverage ~3-4× but risks wrongly equating non-identical products. Explicitly on your "do not implement yet" list — left untouched.

### Known pre-existing test failures (not caused by this work)
- `GmmClustererTests` (4) — non-deterministic Gaussian-mixture clustering.
- `QueueServiceBulkTests`, `QueueFallbackTests` — need seeded hourly DB stats.
- `ShoppingListControllerTests.HeadingToCheckout/CancelCheckout` — need seeded visit rows (return NotFound).
- Confirmed identical before and after this session's changes (91 passed / 8 failed). No new regressions.

---

# FINAL SUMMARY

## 1. What was fixed (all built + verified)
1. **/predict ranking** — coverage-first, then price. No more 1/7 store shown as "recommended". (`RecommendationService.cs`)
2. **Honest partial totals** — "סה״כ ידוע · X מתוך Y" + "הסכום חלקי — ל-N מוצרים אין מחיר בסניף זה" instead of fake full-basket "לתשלום בקופה". (`frontend/app/predict/page.tsx`)
3. **Search ranking** — limit-independent candidate pool (`CandidatePoolSize=400`) + `MatchTier` relevance. Junk barcodes (909090/16012) gone; common terms return high-coverage relevant products. (`ProductsController.cs`)
4. **Mojibake** — "כללי" category, default list name, checkout message repaired to clean Hebrew. (`ShoppingListController.cs`)
5. **Cold-start** — boot warmup compiles query plans; first /predict ~12s → ~0.76s. (`StartupWarmupService.cs` + `Program.cs`)

## 2. What was verified
- Browser (agent-browser, real site): recommended store TA basket = קרפור 6/7 with "סה״כ ידוע · 6 מתוך 7"; coverage list strictly descending.
- Coverage impact: TA 7-staple basket **3/7 → 6/7**; basket B 5/5; basket C 6/7.
- Search top-1 per staple: all relevant + high coverage, zero junk.
- Perf: first predict 0.76s, warm 0.27s. Routes /,/login,/catalog,/predict,/profile all 200, no JS errors. Auth secure (httpOnly cookie), reload-safe.
- Tests: 91 passed / 8 failed (pre-existing only). Frontend & API images build clean.

## 3. What remains (not broken, but improvable)
- "שמן" alone → "שמן קוקוס" (coconut, 540 stores) because canola/olive are barcode-fragmented. Valid but not the most canonical; type "שמן קנולה" for canola.
- Logged-out `/` shows a "שגיאה בטעינת רשימות" toast (should just show login). Minor, auth-adjacent.

## 4. Risky — needs your approval (NOT done)
- **City dropdown dedup** — needs coordinated change across GetCities/predict/catalog/nearest-city or it breaks GPS/coverage. Safe plan written above.
- **Product unification / barcode-family** — biggest coverage lever (~3-4×) but on your do-not-implement-yet list.

## 5. Commands to run tomorrow
```bash
cd "C:\Users\eden adebil\Desktop\superwaze_v20"
# everything is already built & running; if you restart Docker:
docker compose -f docker/docker-compose.yml up -d
# health
curl http://localhost:5000/health ; start http://localhost:3000/
# re-run backend tests (expect 91 pass / 8 known-fail)
cd backend && dotnet test SuperWaze.Api.Tests/SuperWaze.Api.Tests.csproj
```
To review my changes: `RecommendationService.cs`, `ProductsController.cs`, `ShoppingListController.cs`, `StartupWarmupService.cs` (new), `Program.cs`, `frontend/app/predict/page.tsx`.

## 6. Git commits created
- **None — this directory is NOT a git repository** (`git status` → "fatal: not a git repository"). I could not commit. If you want history, run `git init` and I'll stage these 6 files with the commit messages you listed.

## 7. Current status
- Containers: api (healthy, rebuilt with all fixes), frontend (rebuilt with Fix #2), postgres, redis — all up.
- No DB writes, no schema/ETL/Docker-infra changes, no files deleted. Hebrew UTF-8, GPS, and all routes preserved.
