#!/usr/bin/env python3
"""Import Shufersal prices for Ashdod stores only.

Fetches a fresh SAS-signed URL from prices.shufersal.co.il, downloads the
PriceFull file once, then runs import_pricesfull_stream.py for each active
Ashdod Shufersal store.

Usage:
    export SUPERWAZE_DB="postgresql://postgres:postgres@localhost:5432/superwaze"
    python import_ashdod_prices.py

Why a separate script:
    import_all_chains.py runs prices for all 421 Shufersal stores, which takes
    hours. For a local/demo setup only the Ashdod stores are needed.
    Shufersal SAS tokens expire ~30 min after generation, so we fetch a fresh
    URL at runtime rather than hard-coding one.
"""
import os, sys, json, subprocess, tempfile
from datetime import date
from pathlib import Path

import requests

ETL_DIR = Path(__file__).parent
HEADERS = {"User-Agent": "SuperWaze-ETL/1.0 (price-transparency; contact@superwaze.co.il)"}


def db_url() -> str:
    v = os.getenv("SUPERWAZE_DB")
    if not v:
        sys.exit("❌ Missing SUPERWAZE_DB environment variable")
    return v


def get_ashdod_shufersal_stores() -> list[tuple[int, str]]:
    import psycopg
    with psycopg.connect(db_url()) as conn:
        cur = conn.cursor()
        cur.execute("""
            SELECT s.store_id, s.branch_name
            FROM stores s
            JOIN store_chains c ON c.chain_id = s.chain_id
            WHERE c.chain_code = 'SHUFERSAL'
              AND s.city = 'אשדוד'
              AND s.is_active = TRUE
            ORDER BY s.store_id
        """)
        return cur.fetchall()


def fetch_prices_url() -> str:
    result = subprocess.run(
        [sys.executable, str(ETL_DIR / "fetch_transparency_urls.py"), "--chain", "SHUFERSAL"],
        capture_output=True, text=True
    )
    if result.returncode != 0:
        sys.exit(f"❌ fetch_transparency_urls failed:\n{result.stderr}")
    data = json.loads(result.stdout)
    if not data or not data[0].get("prices_url"):
        sys.exit("❌ No prices_url returned for SHUFERSAL")
    return data[0]["prices_url"]


def download(url: str, dest: Path) -> None:
    print(f"  ⬇  Downloading PriceFull from Shufersal CDN...")
    with requests.get(url, stream=True, timeout=300, headers=HEADERS) as r:
        r.raise_for_status()
        with open(dest, "wb") as f:
            for chunk in r.iter_content(1 << 20):
                f.write(chunk)
    print(f"  ✅ Downloaded {dest.stat().st_size / 1_048_576:.1f} MB → {dest.name}")


def main() -> None:
    stores = get_ashdod_shufersal_stores()
    if not stores:
        sys.exit("❌ No active Ashdod Shufersal stores found in DB. "
                 "Run import_storesfull_stream.py first, then seed_ashdod_post_etl.sql.")
    print(f"Found {len(stores)} active Ashdod Shufersal stores")

    print("Fetching fresh Shufersal prices URL...")
    prices_url = fetch_prices_url()
    print(f"  URL: {prices_url[:80]}...")

    run_id = date.today().strftime("%Y%m%d") + "-ASHDOD"
    env = {**os.environ, "SUPERWAZE_DB": db_url()}

    with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
        tmp_path = Path(tmp.name)

    try:
        download(prices_url, tmp_path)
        ok = 0
        for store_id, branch_name in stores:
            print(f"\n  → store_id={store_id} ({branch_name})")
            result = subprocess.run(
                [sys.executable, str(ETL_DIR / "import_pricesfull_stream.py"),
                 "--store_id", str(store_id),
                 "--file", str(tmp_path),
                 "--run_id", run_id],
                env=env, text=True
            )
            if result.returncode == 0:
                ok += 1
            else:
                print(f"  ❌ Failed for store_id={store_id}")
        print(f"\n✅ Done: {ok}/{len(stores)} stores imported")
    finally:
        tmp_path.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
