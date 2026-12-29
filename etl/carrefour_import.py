#!/usr/bin/env python3
"""
carrefour_import.py
-------------------
Imports stores/prices/promotions for the Carrefour Israel group from the
transparency portal at https://prices.carrefour.co.il.

Covers: Carrefour, Mega (absorbed), Yeinot Bitan (absorbed).
Chain codes: CARREFOUR (primary), YENOT_BITAN (if separate stores remain).

Portal type: JavaScript SPA — file list is NOT in the initial HTML.
Files are loaded via internal XHR/JSON API endpoints.

Approach:
  1. Fetch the main page to find the JS bundle(s).
  2. Look for the API base URL / endpoint pattern in the JS bundle (search for
     patterns like "api/", "fileList", "storeId", etc.)
  3. Call the JSON API directly to list files.
  4. Download each gz/xml file and pass to stream importers.

Known pattern for Matrix/Cerberus-based SPAs:
  GET /file/json/dir  (same as publishedprices, but no login required for some)
  OR
  GET /api/files      (custom endpoint)

If the endpoint requires a session/CSRF token, this importer attempts to extract
it from the page's <meta> or JS globals.

Usage:
  export SUPERWAZE_DB="postgresql://postgres:postgres@localhost:5432/superwaze"
  python etl/carrefour_import.py --chain CARREFOUR
  python etl/carrefour_import.py --chain CARREFOUR --max-stores 5

BLOCKER NOTE (2026-06-19):
  prices.carrefour.co.il is confirmed reachable (title: "Carrefour – אתר שקיפות מחירים")
  but file links are loaded via an internal SPA XHR call, not in the initial HTML.
  This importer probes the most common XHR patterns used by Cerberus-based SPAs.
  If none match, it logs the exact HTTP responses and suggests the next step.
"""

import argparse, json, os, re, subprocess, sys, tempfile, time
from pathlib import Path

import requests, urllib3

urllib3.disable_warnings()

ETL_DIR = Path(__file__).parent
BASE    = "https://prices.carrefour.co.il"
UA      = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36"

# Our chain_code → publishedprices-style account or special handling
CHAIN_ACCOUNTS: dict[str, str | None] = {
    "CARREFOUR":  None,   # direct Carrefour portal (no login)
    "YENOT_BITAN": None,  # may redirect to Carrefour portal
}

# XHR endpoint candidates to probe (in order)
XHR_CANDIDATES = [
    "/file/json/dir",
    "/api/files",
    "/api/pricelist",
    "/api/chain/files",
    "/transparency/files",
    "/prices/files",
]


def db_url() -> str:
    v = os.getenv("SUPERWAZE_DB")
    if not v:
        sys.exit("❌ Missing SUPERWAZE_DB")
    return v


def extract_csrf(html: str) -> str | None:
    m = re.search(r'name=["\']csrftoken["\'] content=["\']([^"\']+)["\']', html)
    return m.group(1) if m else None


def probe_file_list(s: requests.Session, chain_id: str | None) -> tuple[str, list[str]]:
    """
    Try known XHR patterns to get a file listing from the Carrefour SPA.
    Returns (endpoint_used, list_of_filenames).
    """
    # First fetch main page (may set cookies, reveal endpoint in JS)
    main = s.get(BASE, timeout=30)
    csrf = extract_csrf(main.text)
    if csrf:
        s.headers["X-CSRFToken"] = csrf

    # Current Carrefour portal embeds the whole file index directly in HTML:
    #   const path = '20260624';
    #   const files = [{"name":"PriceFull...gz", ...}, ...];
    # Download URL is /{path}/{filename}.
    path_match = re.search(r"const\s+path\s*=\s*['\"]([^'\"]+)['\"]", main.text)
    files_match = re.search(r"const\s+files\s*=\s*(\[.*?\])\s*;\s*const\s+branches", main.text, re.S)
    if path_match and files_match:
        try:
            data = json.loads(files_match.group(1))
            names = [x.get("name") for x in data if isinstance(x, dict) and x.get("name")]
            if names:
                s._carrefour_path = path_match.group(1)  # type: ignore[attr-defined]
                return ("embedded-html", names)
        except Exception:
            pass

    # Try publishedprices-style JSON dir listing first (some Cerberus SPAs share the same backend)
    for ep in XHR_CANDIDATES:
        url = BASE + ep
        for method in ("POST", "GET"):
            try:
                payload = {
                    "sEcho": 1, "iColumns": 7, "iDisplayStart": 0,
                    "iDisplayLength": 100000, "cd": "/",
                }
                if method == "POST":
                    r = s.post(url, data=payload, timeout=30)
                else:
                    r = s.get(url, timeout=30)

                if not r.ok:
                    continue
                ct = r.headers.get("content-type", "")
                if "json" not in ct and not r.text.strip().startswith("[{"):
                    continue

                data = r.json()
                # publishedprices format: {"aaData": [{"name": "filename.gz", ...}]}
                if isinstance(data, dict) and "aaData" in data:
                    names = [x.get("name") for x in data["aaData"] if x.get("name")]
                    if names:
                        return (ep, names)
                # plain list format: [{"name": "..."}, ...]
                if isinstance(data, list):
                    names = [x.get("name") or x.get("fileName") or x.get("file")
                             for x in data if isinstance(x, dict)]
                    names = [n for n in names if n]
                    if names:
                        return (ep, names)
            except Exception:
                continue

    # Fallback: scrape links from main page HTML
    gz_links = re.findall(r'href=["\']([^"\']*\.(?:gz|xml))["\']', main.text)
    if gz_links:
        return ("html-links", gz_links)

    # Nothing worked
    return ("none", [])


def download_file(s: requests.Session, filename: str, endpoint_used: str, dest: Path):
    """Download a file; try the detected endpoint and common patterns."""
    path = getattr(s, "_carrefour_path", None)
    candidates = [
        f"{BASE}/{path}/{filename}" if path else "",
        f"{BASE}/file/d/{filename}",
        f"{BASE}/download/{filename}",
        f"{BASE}/prices/{filename}",
        f"{BASE}/{filename}",
    ]
    for url in [u for u in candidates if u]:
        try:
            r = s.get(url, timeout=120)
            if r.ok and len(r.content) > 100:
                dest.write_bytes(r.content)
                return
        except Exception:
            continue
    raise RuntimeError(f"Cannot download {filename} from Carrefour portal")


def run_importer(script: str, args: list[str]) -> bool:
    cmd = [sys.executable, str(ETL_DIR / script)] + args
    r = subprocess.run(cmd, env={**os.environ, "SUPERWAZE_DB": db_url()},
                       capture_output=True, text=True)
    if r.returncode != 0:
        print("    ❌", (r.stderr or r.stdout)[-400:])
    return r.returncode == 0


def latest_per_store(files: list[str], prefix: str) -> dict[str, str]:
    best: dict[str, str] = {}
    patterns = [
        re.compile(rf"^{prefix}\d+-\d+-(\d+)-\d+-\d+\.(?:gz|xml)$", re.I),
        re.compile(rf"^{prefix}\d+-(\d+)-\d+\.(?:gz|xml)$", re.I),
    ]
    for f in files:
        m = next((rx.match(f) for rx in patterns if rx.match(f)), None)
        if m is None:
            continue
        store = m.group(1).lstrip("0") or "0"
        if store not in best or f > best[store]:
            best[store] = f
    return best


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--chain", required=True, choices=list(CHAIN_ACCOUNTS))
    ap.add_argument("--max-stores", type=int)
    ap.add_argument("--skip-promos", action="store_true")
    ap.add_argument("--discover-only", action="store_true", help="list detected files and exit without DB import")
    args = ap.parse_args()
    chain = args.chain.upper()

    s = requests.Session()
    s.verify = False
    s.headers["User-Agent"] = UA

    print(f"🌐 Probing Carrefour SPA at {BASE} for chain {chain} ...")
    endpoint, files = probe_file_list(s, chain_id=None)

    if not files:
        print(f"""
❌ BLOCKER: Could not discover file listing from {BASE}.
   Endpoint probed: {endpoint if endpoint != 'none' else 'none of ' + str(XHR_CANDIDATES)}
   The Carrefour SPA loads its file index via an XHR call not captured here.

   Next steps:
   1. Open https://prices.carrefour.co.il in Chrome DevTools → Network tab.
   2. Filter by XHR/Fetch.
   3. Identify the API call that returns a list of .gz files.
   4. Update XHR_CANDIDATES in this script with the discovered endpoint.
   5. If authentication is required, capture the login flow and add it here.

   Note: Carrefour Israel absorbed Mega and Yeinot Bitan, so this portal likely
   covers all three chains (3 chain_codes: CARREFOUR, YENOT_BITAN, potentially MEGA).
""")
        sys.exit(2)

    print(f"   Endpoint: {endpoint}  |  {len(files)} files")
    gz_files = [f for f in files if f.lower().endswith((".gz", ".xml"))]
    stores_files = sorted([f for f in gz_files if re.match(r'stores', f, re.I)], reverse=True)
    price_files  = [f for f in gz_files if re.match(r'price', f, re.I)]
    promo_files  = [f for f in gz_files if re.match(r'promo', f, re.I)]

    if args.discover_only:
        print(f"   stores files: {len(stores_files)}")
        print(f"   price files: {len(price_files)} | pricefull stores: {len(latest_per_store(price_files, 'PriceFull'))}")
        print(f"   promo files: {len(promo_files)} | promofull stores: {len(latest_per_store(promo_files, 'PromoFull'))}")
        print(f"   sample stores: {stores_files[:3]}")
        print(f"   sample pricefull: {[f for f in price_files if f.startswith('PriceFull')][:5]}")
        return

    RUN_ID = f"car-{int(time.time())}"

    # ── Stores ──────────────────────────────────────────────────
    if stores_files:
        sf = stores_files[0]
        print(f"🏪 Stores: {sf}")
        with tempfile.NamedTemporaryFile(suffix=Path(sf).suffix, delete=False) as tmp:
            sp = Path(tmp.name)
        try:
            download_file(s, sf, endpoint, sp)
            ok = run_importer("import_storesfull_stream.py",
                              ["--chain_code", chain, "--file", str(sp), "--source", "carrefour_spa"])
            print("   stores:", "OK" if ok else "FAILED")
        except Exception as e:
            print(f"   ❌ Stores error: {e}")
        finally:
            sp.unlink(missing_ok=True)

    # ── Map store codes ──────────────────────────────────────────
    import psycopg
    conn = psycopg.connect(db_url()); cur = conn.cursor()
    cur.execute("""SELECT s.branch_code, s.store_id FROM stores s
                   JOIN store_chains c ON c.chain_id=s.chain_id WHERE c.chain_code=%s""", (chain,))
    code_to_id = {(r[0] or "").lstrip("0") or "0": r[1] for r in cur.fetchall()}
    conn.close()
    print(f"   {len(code_to_id)} stores in DB for {chain}")

    # ── Prices ──────────────────────────────────────────────────
    price_map = latest_per_store(price_files, "PriceFull")
    matched = [(st, fn) for st, fn in price_map.items() if st in code_to_id]
    if args.max_stores:
        matched = matched[:args.max_stores]
    print(f"💰 Prices: {len(matched)} stores")
    ok_p = 0
    for st, fn in matched:
        sid = code_to_id[st]
        with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
            fp = Path(tmp.name)
        try:
            download_file(s, fn, endpoint, fp)
            if run_importer("import_pricesfull_stream.py",
                            ["--store_id", str(sid), "--file", str(fp), "--run_id", RUN_ID]):
                ok_p += 1
        except Exception as e:
            print(f"   ❌ {fn}: {e}")
        finally:
            fp.unlink(missing_ok=True)
    print(f"   ✅ prices: {ok_p}/{len(matched)}")

    # ── Promotions ───────────────────────────────────────────────
    if not args.skip_promos:
        promo_map = latest_per_store(promo_files, "PromoFull")
        pm = [(st, fn) for st, fn in promo_map.items() if st in code_to_id]
        if args.max_stores:
            pm = pm[:args.max_stores]
        ok_pr = 0
        for st, fn in pm:
            sid = code_to_id[st]
            with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
                fp = Path(tmp.name)
            try:
                download_file(s, fn, endpoint, fp)
                if run_importer("import_promosfull_stream.py", ["--store_id", str(sid), "--file", str(fp)]):
                    ok_pr += 1
            except Exception as e:
                print(f"   ❌ {fn}: {e}")
            finally:
                fp.unlink(missing_ok=True)
        print(f"   ✅ promos: {ok_pr}/{len(pm)}")

    print(f"\n✅ Done: {chain}")


if __name__ == "__main__":
    main()
