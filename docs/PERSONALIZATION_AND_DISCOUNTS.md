# SuperWaze — Personalization & Discounts (V014)

_Last updated: 2026-06-19_

---

## Overview

V014 adds three personalization layers to SuperWaze:

1. **Product catalog** — browse all priced products with pagination and filters
2. **Smart autocomplete** — Hebrew-normalised, ranking-aware suggest endpoint
3. **User clubs** — personal loyalty-card discounts entered by the user, clearly labelled

---

## 1. Product Catalog (`GET /api/products/catalog`)

### Endpoint

```
GET /api/products/catalog?q=&chainId=&city=&hasPrice=true&hasPromo=false
                         &minPrice=&maxPrice=&categoryId=&page=1&pageSize=24
```

Public (no auth required). Returns a paginated `CatalogPage`:

```json
{
  "total": 77020,
  "page": 1,
  "pageSize": 24,
  "totalPages": 3210,
  "items": [ { "productId": 123, "productName": "חלב טרי 3%", "minPrice": 6.90, "storeCount": 421 } ]
}
```

### Filters

| Param | Type | Description |
|---|---|---|
| `q` | string | Hebrew text search (name or manufacturer) |
| `chainId` | int | Filter to products available in this chain |
| `city` | string | Filter to products available in this city |
| `hasPrice` | bool (default `true`) | Only return products with at least one real price |
| `hasPromo` | bool (default `false`) | Only return products with an active promotion |
| `minPrice` | decimal | Minimum price filter |
| `maxPrice` | decimal | Maximum price filter |
| `page` / `pageSize` | int | Pagination (max pageSize=100) |

### Frontend

`/catalog` — visible in bottom nav (📦 קטלוג). Shows 2-column product grid, chain/city/price filters, add-to-list buttons, and links to `/product/[id]` for full price comparison.

---

## 2. Smart Autocomplete (`GET /api/products/suggest`)

### Endpoint

```
GET /api/products/suggest?q=חל&limit=10
```

Public (no auth required). Returns up to `limit` `ProductSearchResult` objects (same shape as `/search`).

### Hebrew normalisation

Before querying the DB, the input string is normalised:
- Final letters → open form: `ף→פ`, `ך→כ`, `ם→מ`, `ן→נ`, `ץ→צ`

This means typing `חלב` matches products ending with both "חלב" and "חלבים".

### Ranking

Results are ranked by:
1. Prefix match — product name starts with query (highest relevance)
2. Word-start match — any word in product name starts with query
3. Name length — shorter names ranked first (more specific products)

The GIN trigram index (`idx_products_name_trgm`) on `products.product_name` is used to accelerate the ILIKE queries.

### Frontend component

`SearchAutocomplete` (in `components/SearchAutocomplete.tsx`) is a standalone dropdown component:
- 280ms debounce
- Keyboard navigation (arrow up/down, enter, escape)
- Shows `minPrice` hint ("מ-₪X") and store count per result
- `onSelect(product)` callback — if not provided, navigates to `/product/[id]`

Used in: the home page search box now uses `/api/products/suggest` instead of `/api/products/search`.

---

## 3. User Clubs & Loyalty Cards

### What is a "club"?

A user-defined loyalty card or membership club that offers a percentage discount on the entire basket at a specific chain (or all chains). Examples: שופרסל מועדון, ליגה, פרמיום.

### Critical data integrity rules

> **Never present user-defined discounts as official chain promotions.**

All clubs created through this system have `discount_source = 'user_defined'`. The system:

1. **Does not verify** that the chain actually offers the discount
2. **Does not combine** club discounts with official promotions (stacking unknown)
3. **Always labels** club discounts with "הנחה זו לפי הגדרת המשתמש — אין אימות רשמי"
4. **Shows separately** from the official basket cost — `BasketCost` remains the official (promo-applied) price
5. **Takes the best club** for a chain (user may have multiple), but does NOT add them together

### Database

Table: `user_clubs`

| Column | Type | Notes |
|---|---|---|
| `club_id` | SERIAL PK | |
| `user_id` | INT | FK to AspNetUsers |
| `chain_id` | INT \| NULL | NULL = applies to all chains |
| `club_name` | VARCHAR(120) | User's label, e.g. "מועדון שופרסל" |
| `discount_pct` | NUMERIC(5,2) | 5.00 = 5% off entire basket |
| `discount_fixed` | NUMERIC(10,2) | Flat ₪ off basket |
| `min_basket_amount` | NUMERIC(10,2) | Minimum basket before discount applies |
| `discount_source` | VARCHAR(20) | Always `user_defined` via API |
| `notes` | TEXT | User note |
| `is_active` | BOOLEAN | Can be toggled |
| `valid_from` / `valid_to` | DATE | Optional validity range |

### API endpoints

```
GET    /api/clubs                — list current user's clubs
POST   /api/clubs                — create a club
DELETE /api/clubs/{clubId}       — delete a club
PATCH  /api/clubs/{clubId}/toggle — toggle active/inactive
```

All endpoints require authentication (`[Authorize]`).

#### Create request

```json
{
  "chainId": 1,
  "clubName": "מועדון שופרסל",
  "discountPct": 5,
  "minBasketAmount": null,
  "notes": null,
  "validFrom": null,
  "validTo": null
}
```

### How basket comparison uses clubs

When the predict request includes `applyClubs: true`:

1. All user's active, valid clubs are loaded from the DB
2. For each store, matching clubs are found (same chain OR chain-agnostic)
3. The best club (highest savings) that meets `minBasketAmount` is selected
4. Club savings are computed against `basketCostRegular` (pre-promo price)
5. A `ClubDiscount` object is added to the `StoreCard` response
6. **`BasketCost` is not modified** — it remains the official post-promo cost
7. The frontend shows a yellow note card: "עם [club name]: ₪X (חיסכון ₪Y)" + warning

### What remains for future work

- `discount_source = 'admin'`: SuperWaze admin could enter known chain benefits (e.g., Shufersal Club is publicly documented as 5% on store brands)
- `discount_source = 'official'`: If chain transparency feeds ever include club pricing, this source could be used to mark discounts as officially verified
- Stacking logic: currently no stacking — club discount and promo discount are shown independently

---

## 4. Frontend summary

| Feature | Route/Component | Added |
|---|---|---|
| Product catalog | `/catalog` (📦 in nav) | ✓ |
| Smart autocomplete | `SearchAutocomplete.tsx` | ✓ |
| Suggest endpoint used in home | `app/page.tsx` | ✓ |
| Profile clubs section | `/profile` | ✓ |
| Basket applyClubs toggle | `/predict` | ✓ |
| Club discount card in predict | `StoreCardComponent` | ✓ |

---

## 5. What is NOT done (honest gaps)

- No product images (not in transparency feeds)
- No category-based catalog browsing (categories exist in DB but not exposed in filters)
- No admin interface for managing `discount_source = 'admin'` clubs
- No notification when a user's club expires (valid_to passed)
