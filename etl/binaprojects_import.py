#!/usr/bin/env python3
"""
Import/discover Israeli transparency files from BinaProjects portals.

BinaProjects sites expose the same small AJAX API:
  POST Select_Store.aspx
  POST MainIO_Hok.aspx
  POST Download.aspx?FileNm=<name>
"""

import argparse
import os
import re
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from urllib.parse import quote, urljoin

import psycopg
import requests
import urllib3

urllib3.disable_warnings()

ETL_DIR = Path(__file__).parent
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
RUN_ID = f"bina-{int(time.time())}"

CHAINS = {
    "GOOD_PHARM": {"base": "https://goodpharm.binaprojects.com/Main.aspx"},
    "KING_STORE": {"base": "https://kingstore.binaprojects.com/Main.aspx"},
    "MAAYAN_2000": {"base": "http://maayan2000.binaprojects.com/Main.aspx"},
    "ZOL_VEBEGADOL": {"base": "http://zolvebegadol.binaprojects.com/Main.aspx"},
    "SUPER_SAPIR": {"base": "http://supersapir.binaprojects.com/Main.aspx"},
    "SHUK_HAYIR": {"base": "http://shuk-hayir.binaprojects.com/Main.aspx"},
    "SHEFA_BIRKAT_HASHEM": {"base": "http://shefabirkathashem.binaprojects.com/Main.aspx"},
    "CITY_MARKET_KIRYAT_GAT": {"base": "https://citymarketkiryatgat.binaprojects.com/Main.aspx"},
    "KT_SHIVUK": {"base": "https://ktshivuk.binaprojects.com/Main.aspx"},
    "SUPER_BAREKET": {"base": "http://superbareket.binaprojects.com/Main.aspx"},
}


def db_url() -> str:
    value = os.getenv("SUPERWAZE_DB")
    if not value:
        sys.exit("Missing SUPERWAZE_DB")
    return value


def portal_root(base: str) -> str:
    return base.rsplit("/", 1)[0] + "/"


def new_session() -> requests.Session:
    session = requests.Session()
    session.verify = False
    session.headers["User-Agent"] = UA
    return session


def list_files(session: requests.Session, root: str) -> list[dict]:
    session.get(urljoin(root, "Main.aspx"), timeout=45).raise_for_status()
    response = session.post(
        urljoin(root, "MainIO_Hok.aspx"),
        data={"WStore": "", "WDate": "", "WFileType": ""},
        headers={"X-Requested-With": "XMLHttpRequest", "Referer": urljoin(root, "Main.aspx")},
        timeout=90,
    )
    response.raise_for_status()
    try:
        rows = response.json()
    except ValueError as exc:
        sample = response.text[:300].replace("\n", " ")
        raise RuntimeError(f"BinaProjects file listing did not return JSON; sample={sample!r}") from exc
    if not isinstance(rows, list):
        raise RuntimeError(f"BinaProjects file listing returned {type(rows).__name__}, expected list")
    return [row for row in rows if row.get("FileNm")]


def resolve_download_url(session: requests.Session, root: str, filename: str) -> str:
    response = session.post(
        urljoin(root, "Download.aspx?FileNm=" + quote(filename)),
        headers={"X-Requested-With": "XMLHttpRequest", "Referer": urljoin(root, "Main.aspx")},
        timeout=45,
    )
    response.raise_for_status()
    rows = response.json()
    if not rows or not rows[0].get("SPath"):
        raise RuntimeError(f"No download URL for {filename}")
    return rows[0]["SPath"]


def filename(row_or_name: dict | str) -> str:
    return row_or_name if isinstance(row_or_name, str) else row_or_name["FileNm"]


def latest_per_store(rows: list[dict], prefix: str) -> dict[str, str]:
    best: dict[str, str] = {}
    patterns = [
        re.compile(rf"^{prefix}\d+-\d+-(\d+)-\d+\.(?:gz|xml)$", re.I),
        re.compile(rf"^{prefix}\d+-(\d+)-\d+\.(?:gz|xml)$", re.I),
    ]
    for row in rows:
        name = filename(row)
        match = next((rx.match(name) for rx in patterns if rx.match(name)), None)
        if match is None:
            continue
        store = match.group(1).lstrip("0") or "0"
        if store not in best or name > best[store]:
            best[store] = name
    return best


def download(session: requests.Session, root: str, name: str, dest: Path) -> None:
    url = resolve_download_url(session, root, name)
    if not re.match(r"^https?://", url, re.I):
        url = urljoin(root, url)
    response = session.get(url, timeout=120)
    response.raise_for_status()
    dest.write_bytes(response.content)


def normalized_code_map(rows: list[tuple[str | None, int]]) -> dict[str, int]:
    codes: dict[str, int] = {}
    for raw, store_id in rows:
        code = (raw or "").strip()
        if not code:
            continue
        codes[code] = store_id
        codes[code.lstrip("0") or "0"] = store_id
    return codes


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

    root = portal_root(CHAINS[args.chain]["base"])
    session = new_session()
    rows = list_files(session, root)
    if not rows:
        sys.exit(f"{args.chain}: BinaProjects returned 0 file rows from {root}MainIO_Hok.aspx")
    stores = sorted([filename(r) for r in rows if filename(r).lower().startswith("stores")], reverse=True)
    pricefull = latest_per_store(rows, "PriceFull")
    promofull = latest_per_store(rows, "PromoFull")
    price_delta = latest_per_store(rows, "Price")
    promo_delta = latest_per_store(rows, "Promo")

    print(f"{args.chain}: {len(rows)} BinaProjects rows")
    print(f"   stores files: {len(stores)}")
    print(f"   pricefull stores: {len(pricefull)}")
    print(f"   promofull stores: {len(promofull)}")
    print(f"   price delta stores: {len(price_delta)}")
    print(f"   promo delta stores: {len(promo_delta)}")
    print(f"   sample stores: {stores[:3]}")
    print(f"   sample pricefull: {list(pricefull.values())[:5]}")

    if args.discover_only:
        return

    if not stores:
        sample = [filename(r) for r in rows[:10]]
        sys.exit(f"No Stores file found for {args.chain}; rows={len(rows)} sample={sample}")
    if not pricefull:
        sample = [filename(r) for r in rows if filename(r).lower().startswith("price")][:10]
        sys.exit(f"No PriceFull files found for {args.chain}; rows={len(rows)} sample_price_files={sample}")

    with tempfile.NamedTemporaryFile(suffix=Path(stores[0]).suffix, delete=False) as tmp:
        stores_path = Path(tmp.name)
    try:
        download(session, root, stores[0], stores_path)
        ok = run([
            sys.executable,
            str(ETL_DIR / "import_storesfull_stream.py"),
            "--chain_code",
            args.chain,
            "--file",
            str(stores_path),
            "--source",
            "binaprojects",
        ])
        print("   stores import:", "OK" if ok else "FAILED")
        if not ok:
            sys.exit(f"Stores import failed for {args.chain}: {stores[0]}")
    finally:
        stores_path.unlink(missing_ok=True)

    conn = psycopg.connect(db_url())
    cur = conn.cursor()
    cur.execute(
        """SELECT s.branch_code, s.store_id FROM stores s
           JOIN store_chains c ON c.chain_id=s.chain_id WHERE c.chain_code=%s""",
        (args.chain,),
    )
    code_to_id = normalized_code_map(cur.fetchall())
    conn.close()
    print(f"   {len(code_to_id)} normalized store codes in DB for {args.chain}")
    if not code_to_id:
        sys.exit(f"Stores import produced 0 DB stores for {args.chain}; failing hard")

    matched = [(store, name) for store, name in pricefull.items() if store in code_to_id]
    if args.max_stores:
        matched = matched[: args.max_stores]
    ok_prices = 0
    print(f"Importing prices for {len(matched)} stores (of {len(pricefull)} PriceFull stores)...")
    if not matched:
        sys.exit(
            f"0 PriceFull files matched DB stores for {args.chain}; "
            f"sample_db_store_codes={sorted(code_to_id)[:10]}; "
            f"sample_price_store_codes={sorted(pricefull)[:10]}"
        )
    for i, (store, name) in enumerate(matched, 1):
        with tempfile.NamedTemporaryFile(suffix=Path(name).suffix, delete=False) as tmp:
            path = Path(tmp.name)
        try:
            print(f"   [{i}/{len(matched)}] store={store} {name}")
            download(session, root, name, path)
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
    if ok_prices == 0:
        sys.exit(f"0 prices imported for {args.chain}; failing hard")

    if not args.skip_promos:
        promo_matched = [(store, name) for store, name in promofull.items() if store in code_to_id]
        if args.max_stores:
            promo_matched = promo_matched[: args.max_stores]
        ok_promos = 0
        for store, name in promo_matched:
            with tempfile.NamedTemporaryFile(suffix=Path(name).suffix, delete=False) as tmp:
                path = Path(tmp.name)
            try:
                download(session, root, name, path)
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
