#!/usr/bin/env python3
"""
Import/discover transparency files from retailer pages that expose direct links.

Supported:
  HAZI_HINAM   https://shop.hazi-hinam.co.il/Prices
  SUPER_PHARM  https://prices.super-pharm.co.il/
  WOLT         https://wm-gateway.wolt.com/isr-prices/public/v1/index.html
"""

import argparse
import os
import re
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from urllib.parse import urljoin, urlparse

import psycopg
import requests
import urllib3

urllib3.disable_warnings()

ETL_DIR = Path(__file__).parent
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
RUN_ID = f"direct-{int(time.time())}"

CHAINS = {
    "HAZI_HINAM": {
        "base": "https://shop.hazi-hinam.co.il/Prices",
        "pages": [f"https://shop.hazi-hinam.co.il/Prices?p={i}&s=&f=&t=&d=" for i in range(1, 8)],
    },
    "SUPER_PHARM": {
        "base": "https://prices.super-pharm.co.il/",
        "pages": ["https://prices.super-pharm.co.il/"] + [f"https://prices.super-pharm.co.il/?page={i}" for i in range(2, 140)],
    },
    "WOLT": {
        "base": "https://wm-gateway.wolt.com/isr-prices/public/v1/index.html",
        "mode": "index_latest",
    },
}


def db_url() -> str:
    value = os.getenv("SUPERWAZE_DB")
    if not value:
        sys.exit("Missing SUPERWAZE_DB")
    return value


def file_name_from_url(url: str) -> str:
    return Path(urlparse(url).path).name


def discover_urls(chain: str) -> list[str]:
    cfg = CHAINS[chain]
    session = requests.Session()
    session.headers["User-Agent"] = UA
    urls: dict[str, str] = {}
    pages = cfg.get("pages", [])

    if cfg.get("mode") == "index_latest":
        index_url = cfg["base"]
        response = session.get(index_url, timeout=30, verify=False)
        response.raise_for_status()
        date_links = [
            urljoin(index_url, href)
            for href in re.findall(r'href=["\']([^"\']+\.html)["\']', response.text, re.I)
        ]
        pages = date_links[:1]

    for page in pages:
        try:
            response = session.get(page, timeout=30, verify=False)
        except Exception:
            continue
        if not response.ok:
            continue

        for href in re.findall(r'href=["\']([^"\']+)["\']', response.text, re.I):
            if ".gz" not in href.lower() and ".xml" not in href.lower():
                continue
            absolute = urljoin(page, href)
            urls[file_name_from_url(absolute)] = absolute

    return list(urls.values())


def latest_per_store(urls: list[str], prefix: str) -> dict[str, str]:
    best: dict[str, str] = {}
    patterns = [
        re.compile(rf"^{prefix}\d+-\d+-(\d+)-\d+-\d+\.(?:gz|xml)$", re.I),
        re.compile(rf"^{prefix}\d+-(\d+)-\d+\.(?:gz|xml)$", re.I),
    ]
    for url in urls:
        name = file_name_from_url(url)
        match = next((rx.match(name) for rx in patterns if rx.match(name)), None)
        if match is None:
            continue
        store = match.group(1).lstrip("0") or "0"
        if store not in best or name > file_name_from_url(best[store]):
            best[store] = url
    return best


def download(url: str, dest: Path) -> None:
    response = requests.get(url, headers={"User-Agent": UA}, timeout=120, verify=False)
    response.raise_for_status()
    dest.write_bytes(response.content)


def run(cmd: list[str]) -> bool:
    result = subprocess.run(
        cmd,
        env={**os.environ, "SUPERWAZE_DB": db_url()},
        capture_output=True,
        text=True,
    )
    if result.returncode != 0:
        print("    FAIL", (result.stderr or result.stdout)[-300:])
    return result.returncode == 0


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--chain", required=True, choices=sorted(CHAINS))
    parser.add_argument("--max-stores", type=int)
    parser.add_argument("--skip-promos", action="store_true")
    parser.add_argument("--discover-only", action="store_true")
    args = parser.parse_args()

    urls = discover_urls(args.chain)
    stores = sorted([u for u in urls if file_name_from_url(u).lower().startswith("stores")], reverse=True)
    pricefull = latest_per_store(urls, "PriceFull")
    promofull = latest_per_store(urls, "PromoFull")
    price_delta = latest_per_store(urls, "Price")
    promo_delta = latest_per_store(urls, "Promo")

    print(f"{args.chain}: {len(urls)} direct files")
    print(f"   stores files: {len(stores)}")
    print(f"   pricefull stores: {len(pricefull)}")
    print(f"   promofull stores: {len(promofull)}")
    print(f"   price delta stores: {len(price_delta)}")
    print(f"   promo delta stores: {len(promo_delta)}")
    print(f"   sample stores: {[file_name_from_url(u) for u in stores[:3]]}")
    print(f"   sample pricefull: {[file_name_from_url(u) for u in list(pricefull.values())[:5]]}")

    if args.discover_only:
        return

    if not stores:
        sys.exit("No Stores file found")

    with tempfile.NamedTemporaryFile(suffix=Path(file_name_from_url(stores[0])).suffix, delete=False) as tmp:
        stores_path = Path(tmp.name)
    try:
        download(stores[0], stores_path)
        ok = run([
            sys.executable,
            str(ETL_DIR / "import_storesfull_stream.py"),
            "--chain_code",
            args.chain,
            "--file",
            str(stores_path),
            "--source",
            "direct_links",
        ])
        print("   stores import:", "OK" if ok else "FAILED")
    finally:
        stores_path.unlink(missing_ok=True)

    conn = psycopg.connect(db_url())
    cur = conn.cursor()
    cur.execute(
        """SELECT s.branch_code, s.store_id FROM stores s
           JOIN store_chains c ON c.chain_id=s.chain_id WHERE c.chain_code=%s""",
        (args.chain,),
    )
    code_to_id = {(r[0] or "").lstrip("0") or "0": r[1] for r in cur.fetchall()}
    conn.close()

    matched = [(store, url) for store, url in pricefull.items() if store in code_to_id]
    if args.max_stores:
        matched = matched[: args.max_stores]
    ok_prices = 0
    for store, url in matched:
        with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
            path = Path(tmp.name)
        try:
            download(url, path)
            if run([
                sys.executable,
                str(ETL_DIR / "import_pricesfull_stream.py"),
                "--store_id",
                str(code_to_id[store]),
                "--file",
                str(path),
                "--run_id",
                RUN_ID,
            ]):
                ok_prices += 1
        finally:
            path.unlink(missing_ok=True)
    print(f"   prices imported: {ok_prices}/{len(matched)}")

    if not args.skip_promos:
        promo_matched = [(store, url) for store, url in promofull.items() if store in code_to_id]
        if args.max_stores:
            promo_matched = promo_matched[: args.max_stores]
        ok_promos = 0
        for store, url in promo_matched:
            with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
                path = Path(tmp.name)
            try:
                download(url, path)
                if run([
                    sys.executable,
                    str(ETL_DIR / "import_promosfull_stream.py"),
                    "--store_id",
                    str(code_to_id[store]),
                    "--file",
                    str(path),
                ]):
                    ok_promos += 1
            finally:
                path.unlink(missing_ok=True)
        print(f"   promos imported: {ok_promos}/{len(promo_matched)}")


if __name__ == "__main__":
    main()
