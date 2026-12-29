# SuperWaze — Data Coverage Report

_Updated 2026-06-19. Source of truth: live portal tests + official gov.il transparency page + verified DB imports._

---

## Executive Summary

SuperWaze imports real prices from **5 chains** confirmed working. Three more chains
(Freshmarket, Keshet, Dor Alon) are confirmed reachable on `publishedprices.co.il` and
will be imported next. Victory and Machsanei HaShuk require a WebForms-aware importer
(implemented). Carrefour/Mega/Yeinot Bitan require identifying a SPA XHR endpoint (importer
implemented, endpoint pending discovery from browser DevTools). All counts are from the live DB.

A **Data Coverage page** is live at `/coverage` in the frontend, reading from `GET /api/chains`
(no auth required). It shows per-chain status, counts, last import time, and blocker reasons.

---

## Verified results (live DB, 2026-06-19)

| Chain | Stores | Price rows | Cities | Status |
|---|--:|--:|--:|---|
| שופרסל (Shufersal) | 421 | 2,409,442 | 110 | ✅ supported |
| טיב טעם (Tiv Taam) | 53 | 577,722 | 26 | ✅ supported |
| יוחננוף (Yohananof) | 45 | 454,487 | 1* | ✅ supported |
| אושר עד (Osher Ad) | 23 | 162,374 | 21 | ✅ supported |
| רמי לוי (Rami Levy) | 3 | 24,931 | 3 | ✅ supported |
| **TOTAL** | **545** | **3,628,956** | **116** | |

- Products with a real price: **77,020**. Active promotions: **1,569,957**. Chains with prices: **5**.
- *Yohananof's Stores feed leaves the city field largely blank — prices/comparison work by store_id. Minor data-quality gap.
- **Rami Levy**: portal publishes PriceFull for only 2 store codes (044, 070); all 101 branches appear in the Stores file but are not priced. This reflects Rami Levy's actual publication state on the portal.

---

## Per-chain status

| Chain | Source | Reachable | Importer | Status |
|---|---|---|---|---|
| שופרסל | prices.shufersal.co.il (open) | ✅ | import_shufersal_nationwide.py | ✅ supported |
| יוחננוף | publishedprices (yohananof) | ✅ | publishedprices_import.py | ✅ supported |
| טיב טעם | publishedprices (TivTaam) | ✅ | publishedprices_import.py | ✅ supported |
| אושר עד | publishedprices (osherad) | ✅ | publishedprices_import.py | ✅ supported |
| רמי לוי | publishedprices (RamiLevi) | ✅ | publishedprices_import.py | ✅ supported |
| פרשמרקט | publishedprices (freshmarket) | ✅ 271 files | publishedprices_import.py | ⏳ partial — pending import |
| קשת טעמים | publishedprices (Keshet) | ✅ 314 files | publishedprices_import.py | ⏳ partial — pending import |
| דור אלון | publishedprices (doralon) | ✅ 456 files | publishedprices_import.py | ⏳ partial — pending import |
| סטופ מרקט | publishedprices (Stop_Market) | ✅ | publishedprices_import.py | ⏳ partial — pending import |
| סופר יודה | publishedprices (superyuda) | ✅ | publishedprices_import.py | ⏳ partial — pending import |
| ויקטורי | laibcatalog.co.il (WebForms) | ✅ portal | laibcatalog_import.py | ⚠ partial — WebForms postback needed |
| מחסני השוק | laibcatalog.co.il (WebForms) | ✅ portal | laibcatalog_import.py | ⚠ partial — WebForms postback needed |
| קרפור / מגה / יינות ביתן | prices.carrefour.co.il (SPA) | ✅ portal | carrefour_import.py | ⚠ partial — XHR endpoint TBD |
| חצי חינם | publishedprices (?) | ❓ 0 files | publishedprices_import.py | ❌ blocked — account name unknown |
| AM:PM, Super-Pharm, ... | unknown | ❓ | — | ❌ blocked — no endpoint confirmed |

---

## Portal mechanics

### publishedprices.co.il (Cerberus/Matrix)
- **Auth**: POST `/login/user` with `username=password=account_name` + CSRF token from `<meta name="csrftoken">`.
- **File list**: POST `/file/json/dir` → `aaData[].name`
- **Download**: GET `/file/d/{filename}`
- **File naming**: `{Type}{ChainGLN}-{SubCode}-{StoreCode}-{YYYYMMDD}-{HHMM}.gz`
- **Importer**: `etl/publishedprices_import.py --chain {CHAIN_CODE}`

### Shufersal open feed (Cerberus)
- **No auth**. File index paginated: `/FileObject/UpdateCategory?catID=5&storeId=0` (22 pages × 20 files).
- **Importer**: `etl/import_shufersal_nationwide.py`

### laibcatalog.co.il (ASP.NET WebForms)
- **No login** but file listing requires ASP.NET WebForms postback (`__doPostBack` + ViewState + EventValidation).
- Static directory listing returns **403**.
- `etl/laibcatalog_import.py` drives the postback, extracts file links, downloads via `/CompetitionRegulationsFiles/latest/{chainId}/{filename}`.
- **Chain IDs** in dropdown: Victory = `7290696200003`, Machsanei HaShuk = `7290058108879`.
- **Next step**: Run `laibcatalog_import.py` from an Israeli network and verify download succeeds.

### prices.carrefour.co.il (JavaScript SPA)
- Page title: "Carrefour – אתר שקיפות מחירים". Reachable but initial HTML has no file links.
- Files loaded via internal XHR JSON API.
- `etl/carrefour_import.py` probes common Cerberus SPA endpoints (e.g. `/file/json/dir`, `/api/files`).
- **Next step**: Open the site in Chrome DevTools → Network tab → XHR/Fetch → find the file-listing call. Update `XHR_CANDIDATES` in `carrefour_import.py`.

---

## How to rerun imports

```bash
# All working chains (full)
export SUPERWAZE_DB="postgresql://postgres:postgres@localhost:5432/superwaze"
python etl/import_shufersal_nationwide.py

for CHAIN in YOCHANANOF TIV_TAAM OSHAR_AD RAMI_LEVY; do
  python etl/publishedprices_import.py --chain $CHAIN
done

# New chains (after applying V013 migration)
for CHAIN in FRESHMARKET KESHEET_TEAMIM DOR_ALON STOP_MARKET SUPER_YUDA; do
  python etl/publishedprices_import.py --chain $CHAIN
done

# When WebForms/SPA importers are verified:
python etl/laibcatalog_import.py --chain VICTORY
python etl/laibcatalog_import.py --chain MACHSANEI_HASHUK
python etl/carrefour_import.py --chain CARREFOUR
```

---

## Verification checklist (barcode 7290004131074 — חלב תנובה טרי 3% 1 ל׳)

| Chain | Price (last import) | Verified |
|---|---|---|
| שופרסל | ₪6.10 | ✅ |
| אושר עד | ₪6.80 | ✅ |
| רמי לוי | ₪7.20 | ✅ |
| יוחננוף | ₪7.28 | ✅ |
| טיב טעם | ₪7.35 | ✅ |
| פרשמרקט | — | ⏳ pending import |
| ויקטורי | — | ⚠ importer needs verification |
| קרפור | — | ⚠ importer needs verification |

---

## Blockers (machine-readable)

```json
[
  {
    "chain": "VICTORY",
    "status": "partial",
    "blocker": "laibcatalog WebForms postback — chain_id=7290696200003. laibcatalog_import.py implemented. Needs Israeli network access to verify file download.",
    "next_step": "Run: python etl/laibcatalog_import.py --chain VICTORY --max-stores 1"
  },
  {
    "chain": "MACHSANEI_HASHUK",
    "status": "partial",
    "blocker": "laibcatalog WebForms postback — chain_id=7290058108879. Same as Victory.",
    "next_step": "Run: python etl/laibcatalog_import.py --chain MACHSANEI_HASHUK --max-stores 1"
  },
  {
    "chain": "CARREFOUR",
    "status": "partial",
    "blocker": "prices.carrefour.co.il JavaScript SPA. XHR file-listing endpoint not yet identified.",
    "next_step": "Open https://prices.carrefour.co.il in Chrome DevTools → Network → XHR. Find the file-listing call. Update XHR_CANDIDATES in etl/carrefour_import.py."
  },
  {
    "chain": "HAZI_HINAM",
    "status": "blocked",
    "blocker": "publishedprices account name unknown. 'HaziHinam' returns 0 files. gov.il blocked (403).",
    "next_step": "Try accounts: HaziHinam, hazi-hinam, hazihinam, HH — from Israeli network."
  }
]
```

---

## Next priority actions

1. Apply V013 DB migration (adds FRESHMARKET, DOR_ALON + chain registry columns).
2. Import Freshmarket, Keshet, Dor Alon via `publishedprices_import.py`.
3. Run `laibcatalog_import.py` from Israeli network → Victory + Machsanei HaShuk.
4. Identify Carrefour XHR endpoint via DevTools → run `carrefour_import.py`.
5. Resolve Hazi Hinam account name.
6. Implement incremental/delta imports (download only files newer than last import).
7. Schedule nightly ETL via Docker cron or GitHub Actions `nightly-etl.yml`.
