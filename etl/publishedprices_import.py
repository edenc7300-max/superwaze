#!/usr/bin/env python3
"""
Import stores, prices and promotions from PublishedPrices/Cerberus portals.

Supports multiple official portal bases and public credentials from the CPFTA
retailer links page.
"""

import argparse
import os
import re
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from typing import Any
from urllib.parse import quote

import psycopg
import requests
import urllib3

urllib3.disable_warnings()

RUN_ID = f"pp-{int(time.time())}"

ETL_DIR = Path(__file__).parent
DEFAULT_BASE = "https://url.publishedprices.co.il"
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"

ACCOUNTS: dict[str, dict[str, Any]] = {
    "YOCHANANOF":     {"base": DEFAULT_BASE, "username": "yohananof",     "password": ""},
    "TIV_TAAM":       {"base": DEFAULT_BASE, "username": "TivTaam",       "password": ""},
    "OSHAR_AD":       {"base": DEFAULT_BASE, "username": "osherad",       "password": ""},
    "DOR_ALON":       {"base": DEFAULT_BASE, "username": "doralon",       "password": ""},
    "RAMI_LEVY":      {"base": DEFAULT_BASE, "username": "RamiLevi",      "password": ""},
    "KESHEET_TEAMIM": {"base": DEFAULT_BASE, "username": "Keshet",        "password": ""},
    "FRESHMARKET":    {"base": DEFAULT_BASE, "username": "freshmarket",   "password": ""},
    "SALAH_DABAH":    {"base": DEFAULT_BASE, "username": "SalachD",       "password": "12345"},
    "POLITZER":       {"base": DEFAULT_BASE, "username": "politzer",      "password": ""},
    "SUPER_COFIX":    {"base": DEFAULT_BASE, "username": "SuperCofixApp", "password": ""},
    "STOP_MARKET":    {"base": "https://url.retail.publishedprices.co.il", "username": "Stop_Market", "password": ""},
    "YELLOW":         {"base": DEFAULT_BASE, "username": "Paz_bo", "password": "paz468"},
    "SUPER_YUDA":     {
        "base": "https://publishedprices.co.il",
        "base_candidates": ["https://publishedprices.co.il", DEFAULT_BASE],
        "username": "yuda_ho",
        "password": "Yud@147",
        "root_cd": "Yuda",
        "root_candidates": ["Yuda", "/Yuda", "/"],
    },
}


def db_url() -> str:
    v = os.getenv("SUPERWAZE_DB")
    if not v:
        sys.exit("Missing SUPERWAZE_DB")
    return v


def extract_csrf(text: str) -> str:
    match = re.search(r'name="csrftoken" content="([^"]+)"', text)
    if not match:
        raise RuntimeError("Could not find csrftoken")
    return match.group(1)


def login(base: str, username: str, password: str, root_cd: str = "/") -> requests.Session:
    session = requests.Session()
    session.verify = False
    session.headers["User-Agent"] = UA

    token = extract_csrf(session.get(base + "/login", timeout=30).text)
    session.post(
        base + "/login/user",
        data={"username": username, "password": password, "r": "", "csrftoken": token},
        headers={"X-CSRFToken": token},
        timeout=30,
    )

    file_page = session.get(base + "/file", timeout=30)
    session._csrf = extract_csrf(file_page.text)  # type: ignore[attr-defined]
    session._base = base  # type: ignore[attr-defined]
    session._root_cd = root_cd  # type: ignore[attr-defined]
    return session


def list_files(session: requests.Session, root_cd: str | None = None) -> list[str]:
    if root_cd is None:
        root_cd = getattr(session, "_root_cd", "/")
    seen_dirs: set[str] = set()
    files: list[str] = []

    def walk(cd: str, prefix: str = "") -> None:
        if cd in seen_dirs:
            return
        seen_dirs.add(cd)

        response = session.post(
            session._base + "/file/json/dir",  # type: ignore[attr-defined]
            headers={"X-CSRFToken": session._csrf},  # type: ignore[attr-defined]
            data={
                "sEcho": 1,
                "iColumns": 7,
                "iDisplayStart": 0,
                "iDisplayLength": 100000,
                "csrftoken": session._csrf,  # type: ignore[attr-defined]
                "cd": cd,
            },
            timeout=90,
        )
        response.raise_for_status()
        for row in response.json().get("aaData", []):
            name = row.get("name")
            if not name or name in {".", ".."} or "Go Up" in name:
                continue
            if re.search(r"\.(?:gz|xml)$", name, re.I):
                files.append(prefix + name)
                continue
            child_cd = name if cd == "/" else f"{cd.rstrip('/')}/{name}"
            walk(child_cd, prefix + name + "/")

    walk(root_cd)
    return files


def login_and_list(account: dict[str, Any]) -> tuple[requests.Session, list[str]]:
    bases = account.get("base_candidates") or [account["base"]]
    roots = account.get("root_candidates") or [account.get("root_cd", "/")]
    best_session: requests.Session | None = None
    best_files: list[str] = []
    errors: list[str] = []

    for base in bases:
        try:
            session = login(base, account["username"], account["password"], account.get("root_cd", "/"))
        except Exception as exc:
            errors.append(f"{base}: login failed: {exc}")
            continue

        for root in roots:
            try:
                files = list_files(session, root)
            except Exception as exc:
                errors.append(f"{base} root={root}: list failed: {exc}")
                continue
            print(f"   candidate base={base} root={root}: {len(files)} files")
            if len(files) > len(best_files):
                best_session = session
                best_files = files
                session._base = base  # type: ignore[attr-defined]
                session._root_cd = root  # type: ignore[attr-defined]

    if best_session is None:
        detail = "; ".join(errors[-5:]) if errors else "no candidates tried"
        sys.exit(f"PublishedPrices login/list failed for all candidates: {detail}")

    if not best_files:
        detail = "; ".join(errors[-5:]) if errors else "all candidates returned 0 files"
        sys.exit(f"PublishedPrices discovered 0 files; failing hard. Details: {detail}")

    return best_session, best_files


def list_files_flat(session: requests.Session) -> list[str]:
    response = session.post(
        session._base + "/file/json/dir",  # type: ignore[attr-defined]
        headers={"X-CSRFToken": session._csrf},  # type: ignore[attr-defined]
        data={
            "sEcho": 1,
            "iColumns": 7,
            "iDisplayStart": 0,
            "iDisplayLength": 100000,
            "csrftoken": session._csrf,  # type: ignore[attr-defined]
            "cd": getattr(session, "_root_cd", "/"),
        },
        timeout=90,
    )
    response.raise_for_status()
    return [x.get("name") for x in response.json().get("aaData", []) if x.get("name")]


def download(session: requests.Session, name: str, dest: Path) -> None:
    response = session.get(session._base + "/file/d/" + quote(name), timeout=120)  # type: ignore[attr-defined]
    response.raise_for_status()
    dest.write_bytes(response.content)


def latest_per_store(files: list[str], prefix: str) -> dict[str, str]:
    best: dict[str, str] = {}
    patterns = [
        re.compile(rf"^{prefix}\d+-\d+-(\d+)-\d+-\d+\.(?:gz|xml)$", re.I),
        re.compile(rf"^{prefix}\d+-(\d+)-\d+\.(?:gz|xml)$", re.I),
    ]
    for filename in files:
        basename = Path(filename).name
        match = next((rx.match(basename) for rx in patterns if rx.match(basename)), None)
        if match is None:
            continue
        store = match.group(1).lstrip("0") or "0"
        if store not in best or filename > best[store]:
            best[store] = filename
    return best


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
    parser.add_argument("--chain", required=True, help="store_chains.chain_code")
    parser.add_argument("--max-stores", type=int, help="limit number of stores")
    parser.add_argument("--skip-promos", action="store_true")
    parser.add_argument("--discover-only", action="store_true", help="list files and exit without DB import")
    args = parser.parse_args()

    chain = args.chain.upper()
    account = ACCOUNTS.get(chain)
    if not account:
        sys.exit(f"No publishedprices account mapped for chain {chain}. Known: {list(ACCOUNTS)}")

    print(f"Logging in to {account['base']} as '{account['username']}' for {chain} ...")
    session, files = login_and_list(account)
    print(f"   {len(files)} files visible")

    stores_files = sorted([f for f in files if Path(f).name.startswith("Stores")], reverse=True)
    price_map = latest_per_store(files, "PriceFull")
    promo_map = latest_per_store(files, "PromoFull")

    if args.discover_only:
        print(f"   stores files: {len(stores_files)}")
        print(f"   pricefull stores: {len(price_map)}")
        print(f"   promofull stores: {len(promo_map)}")
        print(f"   sample stores: {stores_files[:3]}")
        print(f"   sample pricefull: {list(price_map.values())[:5]}")
        return

    if not stores_files:
        sample = files[:10]
        sys.exit(f"No Stores file found for this account. files={len(files)} sample={sample}")

    if not price_map:
        sample = [f for f in files if Path(f).name.startswith("Price")][:10]
        sys.exit(f"No PriceFull files found for this account. files={len(files)} sample_price_files={sample}")

    stores_file = stores_files[0]
    print(f"Stores file: {stores_file}")
    with tempfile.NamedTemporaryFile(suffix=Path(stores_file).suffix or ".xml", delete=False) as tmp:
        stores_path = Path(tmp.name)
    try:
        download(session, stores_file, stores_path)
        ok = run([
            sys.executable,
            str(ETL_DIR / "import_storesfull_stream.py"),
            "--chain_code",
            chain,
            "--file",
            str(stores_path),
            "--source",
            "publishedprices",
        ])
        print("   stores import:", "OK" if ok else "FAILED")
        if not ok:
            sys.exit(f"Stores import failed for {chain}: {stores_file}")
    finally:
        stores_path.unlink(missing_ok=True)

    conn = psycopg.connect(db_url())
    cur = conn.cursor()
    cur.execute(
        """SELECT s.branch_code, s.store_id FROM stores s
           JOIN store_chains c ON c.chain_id=s.chain_id WHERE c.chain_code=%s""",
        (chain,),
    )
    code_to_id = {(r[0] or "").lstrip("0") or "0": r[1] for r in cur.fetchall()}
    conn.close()
    print(f"   {len(code_to_id)} stores in DB for {chain}")
    if not code_to_id:
        sys.exit(f"Stores import produced 0 DB stores for {chain}; failing hard.")

    matched = [(st, fn) for st, fn in price_map.items() if st in code_to_id]
    if args.max_stores:
        matched = matched[: args.max_stores]
    print(f"Importing prices for {len(matched)} stores (of {len(price_map)} price files)...")
    if not matched:
        sample_db = sorted(code_to_id)[:10]
        sample_price = sorted(price_map)[:10]
        sys.exit(
            f"0 PriceFull files matched DB stores for {chain}; "
            f"sample_db_store_codes={sample_db}; sample_price_store_codes={sample_price}"
        )
    ok_prices = 0
    for i, (store_code, filename) in enumerate(matched, 1):
        store_id = code_to_id[store_code]
        print(f"   [{i}/{len(matched)}] store_code={store_code} store_id={store_id} {filename}")
        with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
            price_path = Path(tmp.name)
        try:
            download(session, filename, price_path)
            if run([
                sys.executable,
                str(ETL_DIR / "import_pricesfull_stream.py"),
                "--store_id",
                str(store_id),
                "--file",
                str(price_path),
                "--run_id",
                RUN_ID,
            ]):
                ok_prices += 1
        finally:
            price_path.unlink(missing_ok=True)
    print(f"   prices imported: {ok_prices}/{len(matched)} stores")
    if ok_prices == 0:
        sys.exit(f"0 prices imported for {chain}; failing hard.")

    if not args.skip_promos:
        promo_matched = [(st, fn) for st, fn in promo_map.items() if st in code_to_id]
        if args.max_stores:
            promo_matched = promo_matched[: args.max_stores]
        print(f"Importing promos for {len(promo_matched)} stores...")
        ok_promos = 0
        for store_code, filename in promo_matched:
            store_id = code_to_id[store_code]
            with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
                promo_path = Path(tmp.name)
            try:
                download(session, filename, promo_path)
                if run([
                    sys.executable,
                    str(ETL_DIR / "import_promosfull_stream.py"),
                    "--store_id",
                    str(store_id),
                    "--file",
                    str(promo_path),
                ]):
                    ok_promos += 1
            finally:
                promo_path.unlink(missing_ok=True)
        print(f"   promos imported: {ok_promos}/{len(promo_matched)} stores")

    print(f"Done: {chain}")


if __name__ == "__main__":
    main()
