#!/usr/bin/env python3
"""
import_shufersal_nationwide.py
-------------------------------
Phase 1: Import all Shufersal stores (nationwide) with correct Hebrew city names.
Phase 2: Collect all per-store price file URLs from the paginated Shufersal index.
Phase 3: For each store, download its PriceFull file and import prices.
Phase 4: Import PromosFull for each store.

Why a separate script from import_ashdod_prices.py:
- import_ashdod_prices.py used ONE price file for all Ashdod stores (wrong).
- Each Shufersal store has its own PriceFull file on their CDN.
- SAS tokens expire in ~30 min — we fetch URLs and download immediately.

Usage:
    export SUPERWAZE_DB="postgresql://postgres:postgres@localhost:5432/superwaze"
    python etl/import_shufersal_nationwide.py
    python etl/import_shufersal_nationwide.py --stores-only
    python etl/import_shufersal_nationwide.py --prices-only
    python etl/import_shufersal_nationwide.py --city תל אביב
    python etl/import_shufersal_nationwide.py --max-stores 50
"""
import argparse, gzip, html, io, json, os, re, subprocess, sys, tempfile, time
from pathlib import Path
from datetime import date
from collections import defaultdict

import requests
import psycopg

ETL_DIR = Path(__file__).parent
HEADERS = {"User-Agent": "SuperWaze-ETL/1.0 (price-transparency; contact@superwaze.co.il)"}
SHUFERSAL_BASE = "https://prices.shufersal.co.il"
TIMEOUT_INDEX  = 30
TIMEOUT_DOWNLOAD = 300

sys.path.insert(0, str(ETL_DIR))
from cbs_city_codes import normalize_city


# ── DB helpers ────────────────────────────────────────────────


def db_url() -> str:
    v = os.getenv("SUPERWAZE_DB")
    if not v:
        sys.exit("❌ Missing SUPERWAZE_DB")
    return v


def get_shufersal_stores(city_filter: str | None = None) -> list[tuple[int, str, str]]:
    """Returns [(store_id, branch_code, city)] for active Shufersal stores."""
    with psycopg.connect(db_url()) as conn:
        cur = conn.cursor()
        sql = """
            SELECT s.store_id, s.branch_code, s.city
            FROM stores s JOIN store_chains c ON c.chain_id = s.chain_id
            WHERE c.chain_code = 'SHUFERSAL' AND s.is_active = TRUE
        """
        if city_filter:
            sql += " AND s.city = %s"
            cur.execute(sql + " ORDER BY s.store_id", (city_filter,))
        else:
            cur.execute(sql + " ORDER BY s.store_id")
        return [(r[0], r[1], r[2]) for r in cur.fetchall()]


# ── Index page helpers ────────────────────────────────────────


def fetch_index_links(catID: int, page: int = 1) -> list[str]:
    """Fetch one page of the Shufersal transparency index and return all .gz hrefs."""
    url = f"{SHUFERSAL_BASE}/FileObject/UpdateCategory?catID={catID}&storeId=0&page={page}"
    r = requests.get(url, headers=HEADERS, timeout=TIMEOUT_INDEX)
    r.raise_for_status()
    links = re.findall(r'href=["\']([^"\']+\.gz[^"\']*)["\']', r.text, re.IGNORECASE)
    return [html.unescape(lk) for lk in links]


def fetch_all_index_links(catID: int) -> list[str]:
    """Collect all file URLs from all pages of a category index."""
    all_links = []
    page = 1
    while True:
        links = fetch_index_links(catID, page)
        if not links:
            break
        all_links.extend(links)
        page += 1
        if page > 30:   # safety cap
            break
    return all_links


def extract_store_code(url: str) -> str | None:
    """
    Extract Shufersal internal store code from URL filename.
    Prices:  PriceFull7290027600007-001-{StoreCode}-{date}-{time}.gz
    Promos:  Promo7290027600007-000-{StoreCode}-{date}-{time}.gz  (no 'Full')
    """
    m = re.search(r'(?:PriceFull|PromoFull|Promo)\d+-\d+-(\d+)-\d+-\d+\.gz', url, re.IGNORECASE)
    return m.group(1).lstrip('0') if m else None


# ── Phase 1: import stores ────────────────────────────────────


def import_stores() -> int:
    """Download and import StoresFull with CBS city code normalization."""
    print("\n📦 Phase 1: Importing Shufersal stores (nationwide)...")
    links = fetch_index_links(catID=5, page=1)
    stores_links = [l for l in links if 'stores' in l.lower() or 'Stores' in l]
    if not stores_links:
        print("  ❌ No StoresFull URL found on index page")
        return 0

    stores_url = sorted(stores_links, reverse=True)[0]
    print(f"  ⬇  {stores_url[:100]}...")

    with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
        tmp_path = Path(tmp.name)

    try:
        with requests.get(stores_url, headers=HEADERS, timeout=TIMEOUT_DOWNLOAD, stream=True) as r:
            r.raise_for_status()
            with open(tmp_path, "wb") as f:
                for chunk in r.iter_content(1 << 20):
                    f.write(chunk)

        result = subprocess.run(
            [sys.executable, str(ETL_DIR / "import_storesfull_stream.py"),
             "--chain_code", "SHUFERSAL", "--file", str(tmp_path), "--batch", "2000"],
            env={**os.environ, "SUPERWAZE_DB": db_url()},
            capture_output=False, text=True
        )
        if result.returncode != 0:
            print("  ❌ import_storesfull failed")
            return 0
    finally:
        tmp_path.unlink(missing_ok=True)

    # Count
    with psycopg.connect(db_url()) as conn:
        cur = conn.cursor()
        cur.execute("""
            SELECT count(*) FROM stores s JOIN store_chains c ON c.chain_id=s.chain_id
            WHERE c.chain_code='SHUFERSAL' AND s.is_active=TRUE
        """)
        n = cur.fetchone()[0]
    print(f"  ✅ Stores in DB: {n}")
    return n


# ── City coordinate lookup ─────────────────────────────────────

# Approximate city-centre coordinates for major Israeli cities.
# Used as fallback when a store has no GPS coordinates from the XML.
CITY_COORDS: dict[str, tuple[float, float]] = {
    'תל אביב-יפו':      (32.0853, 34.7818),
    'ירושלים':           (31.7683, 35.2137),
    'חיפה':              (32.7940, 34.9896),
    'באר שבע':           (31.2520, 34.7915),
    'פתח תקווה':         (32.0879, 34.8878),
    'ראשון לציון':       (31.9730, 34.7925),
    'נתניה':             (32.3215, 34.8532),
    'כפר סבא':           (32.1815, 34.9063),
    'חולון':             (32.0179, 34.7794),
    'רמת גן':            (32.0705, 34.8244),
    'רחובות':            (31.8928, 34.8113),
    'בני ברק':           (32.0843, 34.8338),
    'בת ים':             (32.0218, 34.7500),
    'רעננה':             (32.1817, 34.8709),
    'אשקלון':            (31.6693, 34.5719),
    'רמת השרון':         (32.1457, 34.8375),
    'גבעתיים':           (32.0678, 34.8123),
    'הרצליה':            (32.1654, 34.8425),
    'חדרה':              (32.4330, 34.9189),
    'טבריה':             (32.7952, 35.5312),
    'קרית אתא':          (32.8046, 35.1054),
    'ראש העין':          (32.0956, 34.9565),
    'אילת':              (29.5581, 34.9482),
    'אשדוד':             (31.8004, 34.6497),
    'בית שמש':           (31.7527, 34.9881),
    'קרית אונו':         (32.0620, 34.8649),
    'קרית גת':           (31.6089, 34.7642),
    'יבנה':              (31.8766, 34.7382),
    'מודיעין-מכבים-רעות': (31.8996, 35.0108),
    'חריש':              (32.4596, 35.0284),
    'נס ציונה':          (31.9295, 34.7969),
    'עפולה':             (32.6077, 35.2897),
    'פרדס חנה-כרכור':   (32.4737, 35.0167),
    'קרית מוצקין':       (32.8350, 35.0749),
    'רמלה':              (31.9270, 34.8724),
    'נהריה':             (33.0061, 35.0996),
    'בית שאן':           (32.4974, 35.4972),
    'זכרון יעקב':        (32.5730, 34.9551),
    'יהוד-מונוסון':      (31.9932, 34.8853),
    'קרית ביאליק':       (32.8373, 35.0867),
    'הוד השרון':         (32.1497, 34.8937),
    'צפת':               (32.9636, 35.4958),
    'קרית שמונה':        (33.2070, 35.5685),
    'קצרין':             (32.9945, 35.6924),
    'דימונה':            (31.0691, 35.0310),
    'קרית טבעון':        (32.7200, 35.1167),
    'טירת כרמל':         (32.7635, 34.9712),
    'באר יעקב':          (31.9450, 34.8379),
    'גדרה':              (31.8124, 34.7757),
    'ערד':               (31.2613, 35.2138),
    'אור יהודה':         (32.0277, 34.8535),
    'נשר':               (32.7757, 35.0437),
    'נתיבות':            (31.4222, 34.5861),
    'שוהם':              (31.9985, 34.9543),
    'אלעד':              (32.0553, 34.9517),
    'טירה':              (32.2338, 34.9489),
    'טייבה':             (32.2681, 35.0040),
    'אריאל':             (32.1060, 35.1670),
    'מעלה אדומים':       (31.7724, 35.2969),
    'ביתר עילית':        (31.6960, 35.1258),
    'מודיעין עילית':     (31.9309, 35.0539),
    'סכנין':             (32.8647, 35.3072),
    'עכו':               (32.9238, 35.0727),
    'כרמיאל':            (32.9169, 35.2968),
    'שדרות':             (31.5300, 34.5984),
    'נצרת':              (32.6996, 35.2957),
    'מעלות-תרשיחא':     (32.9977, 35.2722),
    'רהט':               (31.3906, 34.7537),
    'מודיעין-מכבים-רעות': (31.8996, 35.0108),
    'חריש':              (32.4596, 35.0284),
    'מגדל העמק':         (32.6786, 35.2383),
    'ירוחם':             (30.9886, 34.9293),
    'יוקנעם עילית':      (32.6611, 35.1026),
    'אופקים':            (31.3137, 34.6219),
    'עומר':              (31.2616, 34.8550),
    'ראש פינה':          (32.9695, 35.5493),
    'מצפה רמון':         (30.6105, 34.8023),
    'גבעת שמואל':        (32.0770, 34.8481),
    'שפרעם':             (32.8065, 35.1679),
    'רכסים':             (32.7474, 35.0574),
    'קרית עקרון':        (31.8678, 34.8227),
}

DEFAULT_LAT, DEFAULT_LNG = 31.80, 34.65  # Ashdod fallback


def city_coords(city: str) -> tuple[float, float]:
    return CITY_COORDS.get(city, (DEFAULT_LAT, DEFAULT_LNG))


# ── Phase 1b: fix city codes + coordinates ────────────────────


def fix_store_coordinates():
    """Update stores with null coordinates to city-centre coords."""
    print("\n🗺  Fixing store coordinates (null → city-centre fallback)...")
    with psycopg.connect(db_url()) as conn:
        cur = conn.cursor()
        cur.execute("""
            SELECT store_id, city
            FROM stores s JOIN store_chains c ON c.chain_id=s.chain_id
            WHERE c.chain_code='SHUFERSAL' AND s.is_active=TRUE
              AND (latitude IS NULL OR longitude IS NULL)
        """)
        rows = cur.fetchall()
        updated = 0
        for store_id, city in rows:
            lat, lng = city_coords(city)
            cur.execute(
                "UPDATE stores SET latitude=%s, longitude=%s WHERE store_id=%s AND (latitude IS NULL OR longitude IS NULL)",
                (lat, lng, store_id)
            )
            updated += cur.rowcount
        conn.commit()
    print(f"  ✅ Updated {updated} store coordinates")


# ── Phase 2: collect all price URLs ──────────────────────────


def collect_all_price_urls(catID: int = 2) -> dict[str, str]:
    """
    Fetch all pages of the prices (or promos) index.
    Returns {store_code: url} mapping.
    """
    print(f"\n🔍 Collecting price URLs from all index pages (catID={catID})...")
    all_links: list[str] = []
    page = 1
    while True:
        url = f"{SHUFERSAL_BASE}/FileObject/UpdateCategory?catID={catID}&storeId=0&page={page}"
        r = requests.get(url, headers=HEADERS, timeout=TIMEOUT_INDEX)
        r.raise_for_status()
        links = [html.unescape(lk) for lk in re.findall(r'href=["\']([^"\']+\.gz[^"\']*)["\']', r.text, re.IGNORECASE)]
        if not links:
            break
        all_links.extend(links)
        # Check if there's a next page
        if f'page={page+1}' not in r.text:
            break
        page += 1
        if page > 30:
            break

    # Build store_code → URL map
    code_to_url: dict[str, str] = {}
    for lk in all_links:
        code = extract_store_code(lk)
        if code and code not in code_to_url:
            code_to_url[code] = lk

    print(f"  Found {len(all_links)} links → {len(code_to_url)} unique store codes across {page} pages")
    return code_to_url


# ── Phase 3: import prices ────────────────────────────────────


def import_prices_for_stores(
    stores: list[tuple[int, str, str]],
    city_filter: str | None,
    max_stores: int | None,
    run_id: str,
):
    """Download and import prices for each store."""
    print(f"\n💰 Phase 3: Importing Shufersal prices ({len(stores)} stores)...")

    # Collect fresh URLs NOW (SAS tokens valid ~30 min)
    code_to_url = collect_all_price_urls(catID=2)

    # Build branch_code → (store_id, city) map from DB stores
    # branch_code in DB is the numeric StoreID string (possibly zero-padded)
    matched: list[tuple[int, str, str, str]] = []  # (store_id, branch_code, city, url)
    no_url: list[tuple[int, str]] = []

    for store_id, branch_code, city in stores:
        # Try exact match, then strip leading zeros
        url = code_to_url.get(branch_code) or code_to_url.get(branch_code.lstrip('0'))
        if url:
            matched.append((store_id, branch_code, city, url))
        else:
            no_url.append((store_id, branch_code))

    print(f"  Matched {len(matched)} stores to price URLs, {len(no_url)} unmatched")
    if no_url[:5]:
        print(f"  No URL for branch_codes: {[b for _, b in no_url[:10]]}")

    if max_stores:
        matched = matched[:max_stores]
        print(f"  (limited to {max_stores} stores)")

    ok = 0
    for i, (store_id, branch_code, city, url) in enumerate(matched, 1):
        print(f"  [{i}/{len(matched)}] store_id={store_id} branch={branch_code} city={city}")

        with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
            tmp_path = Path(tmp.name)

        try:
            with requests.get(url, headers=HEADERS, timeout=TIMEOUT_DOWNLOAD, stream=True) as r:
                if r.status_code == 404:
                    # SAS token may have expired - skip this store
                    print(f"    ⚠  404 (SAS expired) — skipping")
                    continue
                r.raise_for_status()
                with open(tmp_path, "wb") as f:
                    for chunk in r.iter_content(1 << 20):
                        f.write(chunk)

            result = subprocess.run(
                [sys.executable, str(ETL_DIR / "import_pricesfull_stream.py"),
                 "--store_id", str(store_id),
                 "--file", str(tmp_path),
                 "--run_id", run_id],
                env={**os.environ, "SUPERWAZE_DB": db_url()},
                capture_output=False, text=True
            )
            if result.returncode == 0:
                ok += 1
            else:
                print(f"    ❌ import_prices failed for store_id={store_id}")
        except Exception as e:
            print(f"    ❌ Error: {e}")
        finally:
            tmp_path.unlink(missing_ok=True)

    print(f"\n  ✅ Prices imported: {ok}/{len(matched)} stores")
    return ok


# ── Phase 4: import promos ────────────────────────────────────


def import_promos_for_stores(
    stores: list[tuple[int, str, str]],
    max_stores: int | None,
):
    """Download and import PromosFull for each store."""
    print(f"\n🎁 Phase 4: Importing Shufersal promotions ({len(stores)} stores)...")

    code_to_url = collect_all_price_urls(catID=3)

    matched = []
    for store_id, branch_code, city in stores:
        url = code_to_url.get(branch_code) or code_to_url.get(branch_code.lstrip('0'))
        if url:
            matched.append((store_id, branch_code, url))

    if max_stores:
        matched = matched[:max_stores]

    ok = 0
    for i, (store_id, branch_code, url) in enumerate(matched, 1):
        print(f"  [{i}/{len(matched)}] store_id={store_id} branch={branch_code}")

        with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
            tmp_path = Path(tmp.name)

        try:
            with requests.get(url, headers=HEADERS, timeout=TIMEOUT_DOWNLOAD, stream=True) as r:
                if r.status_code == 404:
                    print(f"    ⚠  404 (SAS expired)")
                    continue
                r.raise_for_status()
                with open(tmp_path, "wb") as f:
                    for chunk in r.iter_content(1 << 20):
                        f.write(chunk)

            result = subprocess.run(
                [sys.executable, str(ETL_DIR / "import_promosfull_stream.py"),
                 "--store_id", str(store_id),
                 "--file", str(tmp_path)],
                env={**os.environ, "SUPERWAZE_DB": db_url()},
                capture_output=False, text=True
            )
            if result.returncode == 0:
                ok += 1
            else:
                print(f"    ❌ promos failed for store_id={store_id}")
        except Exception as e:
            print(f"    ❌ Error: {e}")
        finally:
            tmp_path.unlink(missing_ok=True)

    print(f"\n  ✅ Promos imported: {ok}/{len(matched)} stores")
    return ok


# ── Verification ──────────────────────────────────────────────


def print_db_stats():
    """Print final DB counts."""
    with psycopg.connect(db_url()) as conn:
        cur = conn.cursor()
        cur.execute("SELECT count(*) FROM products")
        n_products = cur.fetchone()[0]
        cur.execute("SELECT count(*) FROM store_prices_latest")
        n_prices = cur.fetchone()[0]
        cur.execute("SELECT count(*) FROM promotions")
        n_promos = cur.fetchone()[0]
        cur.execute("""
            SELECT city, count(*) n FROM stores s JOIN store_chains c ON c.chain_id=s.chain_id
            WHERE c.chain_code='SHUFERSAL' AND s.is_active=TRUE
            GROUP BY city ORDER BY n DESC LIMIT 15
        """)
        top_cities = cur.fetchall()

    print("\n📊 Final DB Stats:")
    print(f"  Products:            {n_products:,}")
    print(f"  Price rows:          {n_prices:,}")
    print(f"  Promotions:          {n_promos:,}")
    print(f"\n  Top Shufersal cities:")
    for city, n in top_cities:
        print(f"    {city:25} {n:4} stores")


# ── Main ──────────────────────────────────────────────────────


def main():
    ap = argparse.ArgumentParser(description="Shufersal nationwide ETL")
    ap.add_argument("--stores-only",  action="store_true", help="Import stores only")
    ap.add_argument("--prices-only",  action="store_true", help="Import prices only (stores must already be in DB)")
    ap.add_argument("--promos-only",  action="store_true", help="Import promos only")
    ap.add_argument("--skip-stores",  action="store_true", help="Skip stores step")
    ap.add_argument("--skip-prices",  action="store_true", help="Skip prices step")
    ap.add_argument("--skip-promos",  action="store_true", help="Skip promos step")
    ap.add_argument("--city",         help="Limit prices to one city (e.g. 'תל אביב-יפו')")
    ap.add_argument("--max-stores",   type=int, help="Max stores for prices/promos (for testing)")
    args = ap.parse_args()

    run_id = date.today().strftime("%Y%m%d") + "-NATIONWIDE"

    # Phase 1 — stores
    if not args.prices_only and not args.promos_only and not args.skip_stores:
        import_stores()
        fix_store_coordinates()

    if args.stores_only:
        print_db_stats()
        return

    # Get store list for prices/promos
    stores = get_shufersal_stores(city_filter=args.city)
    print(f"\n  Total active Shufersal stores in DB: {len(stores)}")
    if args.city:
        print(f"  Filtered to city: {args.city} ({len(stores)} stores)")

    # Phase 3 — prices
    if not args.skip_prices and not args.promos_only:
        import_prices_for_stores(stores, args.city, args.max_stores, run_id)

    # Phase 4 — promos
    if not args.skip_promos and not args.prices_only:
        import_promos_for_stores(stores, args.max_stores)

    print_db_stats()


if __name__ == "__main__":
    main()
