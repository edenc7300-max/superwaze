# SuperWaze — Commercial Readiness Report

_Updated 2026-06-19. Benchmarked against CHP.co.il and Pricez.co.il._

---

## Summary

SuperWaze has a solid technical foundation for a commercial Israeli grocery-comparison
product. The multi-chain data pipeline, product comparison API, basket comparison,
Hebrew RTL frontend, and Docker deployment are all working. The gaps listed below
represent concrete work items required before a real commercial launch.

---

## 1. Data Coverage (CRITICAL)

| Item | Status | Action Required |
|---|---|---|
| Shufersal (421 stores) | ✅ live | Nightly cron |
| Tiv Taam (53), Yohananof (45), Osher Ad (23), Rami Levy (3) | ✅ live | Nightly cron |
| Freshmarket, Keshet, Dor Alon | ⏳ ready to import | Apply V013 + run importers |
| Stop Market, Super Yuda | ⏳ confirmed reachable | Run importers |
| Victory, Machsanei HaShuk | ⚠ importer implemented | Verify laibcatalog WebForms from Israeli network |
| Carrefour / Mega / Yeinot Bitan | ⚠ importer implemented | Identify SPA XHR endpoint via DevTools |
| Hazi Hinam | ❌ account name unknown | Resolve from Israeli network |
| AM:PM, Super-Pharm, city-chains | ❌ no confirmed endpoint | Research from Israeli network + gov.il |
| Rami Levy price coverage | ⚠ only 2/101 branches priced | Pressure chain to publish remaining stores |

**Target**: 10+ chains with real prices before launch. Minimum viable: 7 (add Freshmarket/Keshet/Dor Alon).

---

## 2. Scheduled / Automatic Data Refresh

| Item | Status | Action Required |
|---|---|---|
| Nightly ETL cron | ⚠ shell script exists (`scripts/nightly_etl.sh`) | Wire into Docker cron or GitHub Actions `nightly-etl.yml` |
| Incremental / delta imports | ❌ not implemented | Track `last_etl_success_at` per chain; download only files newer than last import timestamp |
| Import monitoring / alerts | ❌ | Log row counts to a monitoring table; alert if count drops >20% vs previous run |
| Price freshness display | ⚠ `price_update_date` stored but 0 rows for most chains | Fix: Shufersal feed `PriceUpdateDate` field is populated — verify parser; expose in UI |

---

## 3. Product Data Quality

| Item | Status | Action Required |
|---|---|---|
| Barcode normalization | ✅ | Products merged by barcode across chains |
| Product name deduplication | ✅ partial | Names differ per chain; barcode is the canonical key |
| Manufacturer / brand | ⚠ only 82/77K products | Shufersal PriceFull ships empty `ManufacturerName`; improve ETL or supplement from OpenFood Facts |
| Category / taxonomy | ⚠ 5 basic categories | Map product names / barcodes to Israeli grocery taxonomy (e.g. מוצרי חלב, יבש, ירקות) |
| Product images | ❌ none | Not in transparency feeds; source from Open Food Facts, brand manufacturer sites, or license |
| Unit of measure normalization | ⚠ partially stored | Normalize `unit` field across chains (kg/gr/l/ml/unit) for fair per-unit comparisons |
| Private label flag | ✅ | `is_private_label` set when barcode starts with 2 |
| Duplicate barcodes | ✅ handled | ON CONFLICT DO UPDATE for products; latest write wins (safe) |
| Missing barcodes | ✅ logged | ETL skips items with null/empty barcode and logs count |

---

## 4. API Robustness & Performance

| Item | Status | Action Required |
|---|---|---|
| DB indexes | ✅ present | `idx_prices_latest_*`, `idx_products_*`, `idx_stores_*`, `idx_promotions_*` |
| No 5xx in normal flows | ✅ verified | `verify_api.sh` 11/11 all green |
| Full-table scans | ⚠ possible on large baskets | Add `idx_store_prices_latest_product` if needed; monitor EXPLAIN plans in prod |
| Redis caching | ✅ cities/stores cached | Add caching for `/api/chains`, `/api/products/search` (short TTL) |
| Chain registry endpoint | ✅ new | `GET /api/chains` — public, live-computed stats |
| Product search ranking | ✅ | Prefix match first, shorter names first |
| Basket comparison perf | ⚠ | Basket endpoint does multiple N+1 style joins; profile with large lists |
| Rate limiting | ✅ added | ASP.NET rate limiter in Program.cs |
| Input validation | ✅ | FluentValidation used |
| CORS | ✅ | Configured for frontend origin |

---

## 5. Frontend / UX

| Item | Status | Action Required |
|---|---|---|
| Hebrew RTL | ✅ | dir="rtl" on all pages |
| Mobile responsive | ✅ | Tailwind responsive grid |
| Product search (name + barcode) | ✅ | |
| Product page (multi-chain prices, gap, by-chain) | ✅ | |
| Shopping list (add/remove/quantity/clear) | ✅ | |
| Basket comparison (best store, items, missing, savings) | ✅ | |
| Data Coverage page (/coverage) | ✅ new | Live chain registry visible to users |
| Product images | ❌ | No images in feeds; show placeholder or integrate OpenFoodFacts API |
| Price freshness UI ("עודכן X ימים") | ⚠ | Show when `price_update_date` is available; hide when absent (already done) |
| Category filter / browse | ❌ | Search only; no category browsing yet |
| Brand filter | ❌ | Insufficient brand data |
| Favorites / history | ❌ | Not implemented |
| Push notifications (price drops) | ❌ | Infrastructure for WebSocket (SignalR) exists |
| Accessibility (a11y) | ⚠ | Needs audit: color contrast, screen reader labels, focus management |
| PWA / installable | ⚠ | `manifest.json` exists; missing service worker for offline support |
| Navigation (in-store aisle routing) | ✅ | Works with pilot store; needs zone data for all stores |

---

## 6. Authentication & Security

| Item | Status | Action Required |
|---|---|---|
| JWT auth with refresh tokens | ✅ | |
| Password hashing | ✅ | ASP.NET Identity (PBKDF2) |
| Rate limiting | ✅ | |
| HTTPS / SSL | ❌ | Needs TLS termination in prod (nginx + Let's Encrypt or load balancer) |
| CSRF protection | ✅ partial | Refresh token uses httpOnly cookie; JWT in memory |
| Secrets management | ⚠ | JWT key in env var; move to AWS Secrets Manager / Vault for prod |
| Admin roles | ❌ | No admin panel; no role-based access |
| User data GDPR / privacy | ❌ | No data deletion endpoint; no privacy policy |
| API key for external callers | ❌ | Not needed yet, but required if exposing a public API |

---

## 7. Production Infrastructure

| Item | Status | Action Required |
|---|---|---|
| Docker Compose deployment | ✅ | Works locally and on a single VM |
| Multi-container health checks | ✅ | |
| Database backups | ⚠ | `db/backups/` has manual snapshots; set up automated daily `pg_dump` to S3/GCS |
| DB connection pooling | ⚠ | EF Core uses a single pool; add PgBouncer for high concurrency |
| Horizontal scaling | ❌ | Single API container; add load balancer + stateless session for multi-instance |
| Monitoring / APM | ❌ | Serilog to stdout/file; no Datadog/New Relic/Grafana set up |
| Error tracking | ❌ | No Sentry / Rollbar |
| Log aggregation | ❌ | No ELK / Loki / CloudWatch |
| CDN for static assets | ❌ | Next.js on port 3000; needs CloudFront / Fastly for prod |
| Domain + DNS | ❌ | No domain registered |
| Reverse proxy (nginx) | ⚠ | `docker/nginx.conf` exists for Docker prod; verify TLS config |

---

## 8. Travel-Time & Queue Model

| Item | Status | Action Required |
|---|---|---|
| Travel time | ⚠ heuristic (Haversine + speed estimate) | Replace with real routing (Google Maps Distance Matrix, OSRM, or Waze) |
| Queue prediction | ✅ heuristic (EWMA + stochastic model) | Validate with real queue data from production users |
| User location | ✅ browser geolocation | Add server-side fallback (IP geolocation) |
| Store coordinates | ✅ for ETL-imported stores | Many ETL stores missing lat/lon; enrich with Google Places / OpenStreetMap geocoding |
| In-store navigation zones | ⚠ only for pilot store | Map zones for all real stores (manual or from chain data) |

---

## 9. Legal / Compliance

| Item | Status | Action Required |
|---|---|---|
| Price transparency data license | ✅ | CPFTA requires publication; use is legal for comparison |
| Terms of service | ❌ | Need ToS, privacy policy, cookie notice |
| Affiliate / commercial model | ❌ | Not defined |
| Chain approval | ❌ | Some chains may object; consult legal counsel |
| GDPR / Israeli Privacy Law | ❌ | User data handling policy needed |

---

## 10. Pre-Launch Checklist

- [ ] Apply V013 migration
- [ ] Import Freshmarket, Keshet, Dor Alon (3 more chains → 8 total)
- [ ] Verify laibcatalog importer (Victory, Machsanei HaShuk) from Israeli network
- [ ] Identify Carrefour SPA XHR endpoint → import Carrefour group
- [ ] Nightly ETL cron wired (GitHub Actions or Docker cron)
- [ ] HTTPS / TLS in production
- [ ] Automated DB backups to object storage
- [ ] Error monitoring (Sentry or similar)
- [ ] Product images (even placeholder from chain logos)
- [ ] Store coordinates enriched (geocoding for ETL stores)
- [ ] a11y audit + fix critical issues
- [ ] Load / stress test (`k6` or `locust`) with simulated Israeli traffic
- [ ] `verify_api.sh` 11/11 passing in prod environment
- [ ] Legal review + ToS

---

## Gap Score vs. Competitors

| Feature | CHP.co.il | Pricez.co.il | SuperWaze |
|---|---|---|---|
| Chain coverage | 12+ chains | 8+ chains | 5 live, 8+ ready |
| Product search | ✅ | ✅ | ✅ |
| Barcode search | ✅ | ✅ | ✅ |
| Product page (multi-chain) | ✅ | ✅ | ✅ |
| Price gap ₪ + % | ✅ | ✅ | ✅ |
| Shopping basket comparison | ❌ | ❌ | ✅ (unique) |
| Queue / wait time | ❌ | ❌ | ✅ (unique) |
| Travel cost model | ❌ | ❌ | ✅ (unique) |
| Product images | ✅ | ✅ | ❌ |
| Category browse | ✅ | ✅ | ❌ |
| Brand filter | ✅ | ✅ | ⚠ limited |
| Mobile app | ✅ | ✅ | ⚠ PWA only |
| Data Coverage page | ❌ | ❌ | ✅ (new) |

SuperWaze is **unique** in basket comparison, queue wait time, and travel cost modeling.
These are the differentiated features to emphasize in go-to-market.
