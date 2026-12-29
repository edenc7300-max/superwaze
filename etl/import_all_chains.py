"""
import_all_chains.py
--------------------
אורקסטרטור ראשי — מריץ ETL מלא לכל הרשתות:
  1. מגלה URLs אמיתיים (fetch_transparency_urls)
  2. מוריד StoresFull + PricesFull + PromosFull לכל רשת
  3. מייבא לDB
  4. מדפיס סיכום + יוצא עם קוד שגיאה אם רשת נכשלה

שימוש:
  python import_all_chains.py                         # כל הרשתות
  python import_all_chains.py --chain SHUFERSAL       # רשת אחת
  python import_all_chains.py --skip-promos           # ללא מבצעים (מהיר יותר)
  python import_all_chains.py --workers 3             # 3 רשתות במקביל
  python import_all_chains.py --dry-run               # בדוק URLs בלבד, ללא ייבוא
"""

import argparse, json, os, subprocess, sys, tempfile, time
from concurrent.futures import ThreadPoolExecutor, as_completed
from datetime import date
from pathlib import Path
import requests

SCRIPT_DIR   = Path(__file__).parent
CHAINS_CFG   = SCRIPT_DIR / "chains_config.json"
FETCH_URLS   = SCRIPT_DIR / "fetch_transparency_urls.py"
IMPORT_STORES = SCRIPT_DIR / "import_storesfull_stream.py"
IMPORT_PRICES = SCRIPT_DIR / "import_pricesfull_stream.py"
IMPORT_PROMOS = SCRIPT_DIR / "import_promosfull_stream.py"

REQUEST_TIMEOUT = 120   # seconds for file downloads
HEADERS = {
    "User-Agent": "SuperWaze-ETL/1.0 (price-transparency; contact@superwaze.co.il)"
}

# ──────────────────────────────────────────────
# Helpers
# ──────────────────────────────────────────────

def db_url() -> str:
    v = os.getenv("SUPERWAZE_DB")
    if not v:
        sys.exit("❌ Missing SUPERWAZE_DB environment variable")
    return v


def run_id() -> str:
    return date.today().strftime("%Y%m%d") + "-0400"


def download(url: str, dest: Path, label: str) -> bool:
    """Download a URL to dest. Returns True on success."""
    if not url:
        print(f"    ⏭  {label}: no URL — skipping")
        return False
    try:
        print(f"    ⬇  {label}: {url}")
        with requests.get(url, stream=True, timeout=REQUEST_TIMEOUT, headers=HEADERS) as r:
            r.raise_for_status()
            with open(dest, "wb") as f:
                for chunk in r.iter_content(chunk_size=1 << 20):  # 1 MB
                    f.write(chunk)
        size_mb = dest.stat().st_size / 1_048_576
        print(f"       ✅ {label}: {size_mb:.1f} MB → {dest.name}")
        return True
    except Exception as e:
        print(f"       ❌ {label} download failed: {e}")
        return False


def run_script(script: Path, args: list[str], label: str) -> bool:
    """Run a Python ETL sub-script. Returns True on success."""
    cmd = [sys.executable, str(script)] + args
    env = {**os.environ, "SUPERWAZE_DB": db_url()}
    result = subprocess.run(cmd, env=env, capture_output=False, text=True)
    if result.returncode != 0:
        print(f"    ❌ {label} failed (exit {result.returncode})")
        return False
    return True


def get_store_ids_for_chain(chain_code: str) -> list[int]:
    """Query DB for all store_ids belonging to this chain."""
    import psycopg
    try:
        with psycopg.connect(db_url()) as conn:
            cur = conn.cursor()
            cur.execute("""
                SELECT s.store_id, s.branch_code
                FROM stores s
                JOIN store_chains c ON c.chain_id = s.chain_id
                WHERE c.chain_code = %s AND s.is_active = TRUE
                ORDER BY s.store_id
            """, (chain_code,))
            rows = cur.fetchall()
            return [(r[0], r[1]) for r in rows]
    except Exception as e:
        print(f"    ⚠️  Could not query stores for {chain_code}: {e}")
        return []


# ──────────────────────────────────────────────
# Per-chain ETL
# ──────────────────────────────────────────────

def etl_chain(chain_cfg: dict, resolved: dict, opts: argparse.Namespace) -> dict:
    """
    Run full ETL for one chain.
    Returns a result dict: {chain_code, ok, duration_s, errors}
    """
    code      = chain_cfg["chain_code"]
    name      = chain_cfg.get("chain_name", code)
    rid       = run_id()
    t0        = time.time()
    errors    = []

    print(f"\n{'='*60}")
    print(f"🏪  {name} ({code})  run_id={rid}")
    print(f"{'='*60}")

    if opts.dry_run:
        print(f"  [dry-run] stores={resolved.get('stores_url')}")
        print(f"  [dry-run] prices={resolved.get('prices_url')}")
        print(f"  [dry-run] promos={resolved.get('promos_url')}")
        return {"chain_code": code, "ok": True, "duration_s": 0, "errors": []}

    with tempfile.TemporaryDirectory(prefix=f"sw_{code}_") as tmpdir:
        tmp = Path(tmpdir)

        # ── Step 1: Import StoresFull ──────────────────────────
        stores_file = tmp / "StoresFull.xml.gz"
        if download(resolved.get("stores_url"), stores_file, "StoresFull"):
            ok = run_script(IMPORT_STORES, [
                "--chain_code", code,
                "--file",       str(stores_file),
                "--source",     "etl_auto",
            ], "import_storesfull")
            if not ok:
                errors.append("import_storesfull failed")
        else:
            errors.append("StoresFull download failed")

        # ── Step 2: Get store list from DB ────────────────────
        stores = get_store_ids_for_chain(code)
        if not stores:
            print(f"  ⚠️  No stores in DB for {code} — skipping prices/promos")
            errors.append("no stores in DB")
        else:
            prices_url = resolved.get("prices_url")
            promos_url = resolved.get("promos_url")

            if prices_url:
                # Download once, import for every store
                prices_file = tmp / "PriceFull.xml.gz"
                if download(prices_url, prices_file, "PriceFull"):
                    for store_id, branch_code in stores:
                        ok = run_script(IMPORT_PRICES, [
                            "--store_id", str(store_id),
                            "--file",     str(prices_file),
                            "--run_id",   rid,
                        ], f"import_prices store={store_id}")
                        if not ok:
                            errors.append(f"import_prices store={store_id}")
                else:
                    errors.append("PriceFull download failed")

            if not opts.skip_promos and promos_url:
                promos_file = tmp / "PromosFull.xml.gz"
                if download(promos_url, promos_file, "PromosFull"):
                    for store_id, _ in stores:
                        ok = run_script(IMPORT_PROMOS, [
                            "--store_id", str(store_id),
                            "--file",     str(promos_file),
                        ], f"import_promos store={store_id}")
                        if not ok:
                            errors.append(f"import_promos store={store_id}")
                else:
                    errors.append("PromosFull download failed")

    duration = round(time.time() - t0, 1)
    status = "✅" if not errors else "⚠️ "
    print(f"\n  {status} {name}: done in {duration}s  errors={errors or 'none'}")
    return {"chain_code": code, "ok": not errors, "duration_s": duration, "errors": errors}


# ──────────────────────────────────────────────
# URL discovery
# ──────────────────────────────────────────────

def resolve_urls(chain_codes: list[str]) -> dict[str, dict]:
    """Run fetch_transparency_urls for all requested chains. Returns {chain_code: resolved}."""
    cmd = [sys.executable, str(FETCH_URLS), "--all"]
    env = {**os.environ}
    result = subprocess.run(cmd, capture_output=True, text=True, env=env)
    if result.returncode != 0:
        print(f"❌ fetch_transparency_urls failed:\n{result.stderr}")
        sys.exit(1)
    try:
        all_resolved = json.loads(result.stdout)
    except json.JSONDecodeError as e:
        print(f"❌ Could not parse URL discovery output: {e}\n{result.stdout[:500]}")
        sys.exit(1)
    return {r["chain_code"]: r for r in all_resolved if r["chain_code"] in chain_codes}


# ──────────────────────────────────────────────
# Main
# ──────────────────────────────────────────────

def main():
    ap = argparse.ArgumentParser(description="SuperWaze multi-chain ETL orchestrator")
    ap.add_argument("--chain",        help="Single chain code. Omit to run all.")
    ap.add_argument("--workers",      type=int, default=2,
                    help="Max parallel chains (default: 2, keep low to avoid IP blocks)")
    ap.add_argument("--skip-promos",  action="store_true", help="Skip PromosFull import")
    ap.add_argument("--dry-run",      action="store_true", help="Discover URLs only, don't import")
    opts = ap.parse_args()

    # Load chain config
    with open(CHAINS_CFG, encoding="utf-8") as f:
        all_chains = json.load(f)

    if opts.chain:
        chains = [c for c in all_chains if c["chain_code"] == opts.chain]
        if not chains:
            sys.exit(f"❌ Unknown chain: {opts.chain}")
    else:
        chains = all_chains

    chain_codes = [c["chain_code"] for c in chains]
    print(f"🔍 Resolving transparency URLs for: {', '.join(chain_codes)}")
    resolved_map = resolve_urls(chain_codes)

    missing = [code for code in chain_codes if code not in resolved_map]
    if missing:
        print(f"⚠️  No URLs resolved for: {', '.join(missing)}")

    # Run ETL
    results = []
    t_start = time.time()

    if opts.workers == 1 or opts.dry_run:
        for chain_cfg in chains:
            code = chain_cfg["chain_code"]
            if code not in resolved_map:
                results.append({"chain_code": code, "ok": False, "errors": ["no_urls_resolved"]})
                continue
            results.append(etl_chain(chain_cfg, resolved_map[code], opts))
    else:
        with ThreadPoolExecutor(max_workers=opts.workers) as pool:
            futures = {
                pool.submit(etl_chain, chain_cfg, resolved_map.get(chain_cfg["chain_code"], {}), opts): chain_cfg["chain_code"]
                for chain_cfg in chains
                if chain_cfg["chain_code"] in resolved_map
            }
            for fut in as_completed(futures):
                results.append(fut.result())

    # Summary
    elapsed = round(time.time() - t_start, 1)
    ok_count = sum(1 for r in results if r["ok"])
    print(f"\n{'='*60}")
    print(f"📊 SUMMARY  total={len(results)}  ok={ok_count}  failed={len(results)-ok_count}  time={elapsed}s")
    for r in results:
        icon = "✅" if r["ok"] else "❌"
        print(f"  {icon}  {r['chain_code']:25s}  {r.get('duration_s', 0)}s  {r.get('errors') or ''}")
    print(f"{'='*60}")

    if ok_count < len(results):
        sys.exit(1)  # Signal failure to CI


if __name__ == "__main__":
    main()
