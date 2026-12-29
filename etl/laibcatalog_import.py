#!/usr/bin/env python3
"""
laibcatalog_import.py
---------------------
Imports stores/prices/promotions for chains published via the ASP.NET WebForms
transparency portal at http://laibcatalog.co.il (also known as laibcatalog.co.il).

Chains served by this portal (as of 2026-06):
  - ויקטורי (Victory)         chain_code = VICTORY
  - מחסני השוק (Machsanei HaShuk)  chain_code = MACHSANEI_HASHUK
  - ה.כהן (H.Cohen)            chain_code = HCOHEN  (if present)

How the portal works:
  1. GET /NBcompetitionRegulations.aspx → returns page with __VIEWSTATE + __EVENTVALIDATION
     and a <select id="chainId"> dropdown listing chain IDs.
  2. POST /NBcompetitionRegulations.aspx with:
       __VIEWSTATE=..., __EVENTVALIDATION=...,
       ctl00$MainContent$ddlChain=<chain_id>,
       __EVENTTARGET=ctl00$MainContent$ddlChain, __EVENTARGUMENT=
       → returns file table for the selected chain.
  3. Parse <a href="..."> links ending in .gz or .xml — these are file paths.
     Files are served at /CompetitionRegulationsFiles/latest/<chainId>/<filename>
     OR at the href value directly.

Usage:
  export SUPERWAZE_DB="postgresql://postgres:postgres@localhost:5432/superwaze"
  python etl/laibcatalog_import.py --chain VICTORY
  python etl/laibcatalog_import.py --chain MACHSANEI_HASHUK --max-stores 3

BLOCKER NOTE (2026-06-19):
  The file listing requires driving the ASP.NET __doPostBack / ViewState flow.
  Direct directory access to /CompetitionRegulationsFiles/ returns HTTP 403.
  This importer implements the WebForms postback flow to discover file names.
"""

import argparse, os, re, subprocess, sys, tempfile, time
from pathlib import Path
from typing import Optional

import requests, urllib3
from lxml import html as lxhtml

urllib3.disable_warnings()

ETL_DIR = Path(__file__).parent
BASE    = "http://laibcatalog.co.il"
WEBAPI  = "https://laibcatalog.co.il/webapi"
UA      = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"

# Our chain_code → laibcatalog numeric chain ID
# These IDs are the <option value="..."> values in the ddlChain dropdown.
# Values confirmed by inspecting the portal HTML (2026-06-19).
CHAIN_IDS: dict[str, str] = {
    "VICTORY":          "7290696200003",   # ויקטורי
    "MACHSANEI_HASHUK": "7290661400001",   # מחסני השוק
    "HCOHEN":           "7290455000004",   # H.Cohen
}

FILE_DOWNLOAD_BASE = f"{BASE}/CompetitionRegulationsFiles/latest"


def db_url() -> str:
    v = os.getenv("SUPERWAZE_DB")
    if not v:
        sys.exit("Missing SUPERWAZE_DB")
    return v


def get_viewstate(session: requests.Session, page_html: str) -> dict[str, str]:
    """Extract ASP.NET hidden fields needed for postback."""
    doc = lxhtml.fromstring(page_html)
    fields = {}
    for name in ("__VIEWSTATE", "__EVENTVALIDATION", "__VIEWSTATEGENERATOR"):
        el = doc.get_element_by_id(name, None)
        if el is not None:
            fields[name] = el.get("value", "")
    return fields


def fetch_file_list(session: requests.Session, chain_id: str) -> list[str]:
    """
    Get the file listing for a chain.
    Returns list of filenames (not full paths).
    """
    # New official portals:
    #   https://laibcatalog.co.il/victory/index.html
    #   https://laibcatalog.co.il/mshuk/index.html
    # expose JSON at /webapi/api/getfiles?edi={chain_id}.
    try:
        r_api = session.get(f"{WEBAPI}/api/getfiles", params={"edi": chain_id}, timeout=30)
        if r_api.ok and "json" in r_api.headers.get("content-type", "").lower():
            data = r_api.json()
            names = [x.get("fileName") for x in data if isinstance(x, dict) and x.get("fileName")]
            if names:
                return sorted(names)
    except Exception:
        pass

    # Legacy fallback: drive the WebForms postback.
    page_url = f"{BASE}/NBcompetitionRegulations.aspx"

    # Step 1: GET the page to get initial ViewState
    r0 = session.get(page_url, timeout=30)
    r0.raise_for_status()
    vs = get_viewstate(session, r0.text)
    if not vs.get("__VIEWSTATE"):
        raise RuntimeError("Could not extract __VIEWSTATE from laibcatalog page")

    # Step 2: POST with chain selection to trigger dropdown postback
    payload = {
        "__EVENTTARGET":   "ctl00$MainContent$ddlChain",
        "__EVENTARGUMENT": "",
        "ctl00$MainContent$ddlChain": chain_id,
        **vs,
    }
    r1 = session.post(page_url, data=payload, timeout=30)
    r1.raise_for_status()

    # Step 3: Also POST with the file type selected (StoresFull, PriceFull, PromoFull)
    # Some portals require clicking "show" after selecting the chain.
    vs2 = get_viewstate(session, r1.text)

    # Try to find a submit button or trigger a second postback for "PriceFull"
    payload2 = {
        "__EVENTTARGET":   "ctl00$MainContent$btnShow",
        "__EVENTARGUMENT": "",
        "ctl00$MainContent$ddlChain": chain_id,
        **vs2,
    }
    r2 = session.post(page_url, data=payload2, timeout=30)
    # Ignore errors here — some portals don't have btnShow

    # Parse both responses for file links
    filenames = set()
    for html_text in [r1.text, r2.text if r2.ok else ""]:
        doc = lxhtml.fromstring(html_text)
        for a in doc.xpath("//a[@href]"):
            href = a.get("href", "")
            fn = href.split("/")[-1]
            if fn.lower().endswith((".gz", ".xml")) and any(
                fn.lower().startswith(p) for p in ("stores", "price", "promo")
            ):
                filenames.add(fn)

    # Some WebForms states return files for a different selected/default chain.
    # Keep only files whose encoded chain id matches the requested chain.
    return sorted(f for f in filenames if chain_id in f)


def download_file(session: requests.Session, chain_id: str, filename: str, dest: Path):
    """Try several URL patterns used by laibcatalog for downloading files."""
    urls = [
        f"{WEBAPI}/{chain_id}/{filename}",
        f"{FILE_DOWNLOAD_BASE}/{chain_id}/{filename}",
        f"{BASE}/NBcompetitionRegulations.aspx?chainId={chain_id}&file={filename}",
        f"{BASE}/{filename}",
    ]
    for url in urls:
        try:
            r = session.get(url, timeout=120)
            prefix = r.content[:200].lstrip().lower()
            if r.ok and len(r.content) > 100 and not prefix.startswith(b"<!doctype") and b"<html" not in prefix:
                dest.write_bytes(r.content)
                return
        except Exception:
            continue
    raise RuntimeError(f"Could not download {filename} for chain {chain_id}")


def run_importer(script: str, args: list[str]) -> bool:
    cmd = [sys.executable, str(ETL_DIR / script)] + args
    r = subprocess.run(cmd, env={**os.environ, "SUPERWAZE_DB": db_url()},
                       capture_output=True, text=True)
    if r.returncode != 0:
        print("    FAIL", (r.stderr or r.stdout)[-400:])
    return r.returncode == 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--chain", required=True, help="store_chains.chain_code (VICTORY or MACHSANEI_HASHUK)")
    ap.add_argument("--max-stores", type=int, help="limit number of price files")
    ap.add_argument("--skip-promos", action="store_true")
    ap.add_argument("--discover-only", action="store_true", help="list detected files and exit without DB import")
    args = ap.parse_args()

    chain = args.chain.upper()
    chain_id = CHAIN_IDS.get(chain)
    if not chain_id:
        sys.exit(f"Unknown chain {chain}. Known: {list(CHAIN_IDS)}")

    s = requests.Session()
    s.verify = False
    s.headers["User-Agent"] = UA

    print(f"Fetching file list for {chain} (laibcatalog chain_id={chain_id}) ...")
    try:
        files = fetch_file_list(s, chain_id)
    except Exception as e:
        print(f"Could not fetch file list: {e}")
        print("   BLOCKER: The WebForms postback did not return downloadable file links.")
        print("   Check whether laibcatalog.co.il is reachable and whether the chain dropdown")
        print(f"  contains chain_id={chain_id}. Try opening {BASE}/NBcompetitionRegulations.aspx")
        print("   in a browser and inspecting the file table for this chain.")
        sys.exit(1)

    print(f"   Found {len(files)} files: {files[:5]}{'...' if len(files)>5 else ''}")

    stores_files = sorted([f for f in files if f.lower().startswith("stores")], reverse=True)
    price_files  = sorted([f for f in files if f.lower().startswith("price")], reverse=True)
    promo_files  = sorted([f for f in files if f.lower().startswith("promo")], reverse=True)

    if args.discover_only:
        print(f"   stores files: {len(stores_files)}")
        print(f"   price files: {len(price_files)}")
        print(f"   promo files: {len(promo_files)}")
        print(f"   sample stores: {stores_files[:3]}")
        print(f"   sample price: {price_files[:5]}")
        return

    RUN_ID = f"laib-{int(time.time())}"

    # ── Stores ──────────────────────────────────────────────────
    if stores_files:
        sf = stores_files[0]
        print(f"🏪 Stores file: {sf}")
        with tempfile.NamedTemporaryFile(suffix=Path(sf).suffix or ".xml", delete=False) as tmp:
            sp = Path(tmp.name)
        try:
            download_file(s, chain_id, sf, sp)
            ok = run_importer("import_storesfull_stream.py",
                              ["--chain_code", chain, "--file", str(sp), "--source", "laibcatalog"])
            print("   stores import:", "OK" if ok else "FAILED")
        except Exception as e:
            print(f"   Stores download error: {e}")
        finally:
            sp.unlink(missing_ok=True)
    else:
        print("   ⚠ No StoresFull file found")

    # ── Prices ──────────────────────────────────────────────────
    # For laibcatalog, price files may be per-store or single-store chains.
    # Use latest file per store code (same convention as publishedprices).
    import psycopg
    conn = psycopg.connect(db_url()); cur = conn.cursor()
    cur.execute("""SELECT s.branch_code, s.store_id FROM stores s
                   JOIN store_chains c ON c.chain_id=s.chain_id WHERE c.chain_code=%s""", (chain,))
    code_to_id = {(r[0] or "").lstrip("0") or "0": r[1] for r in cur.fetchall()}
    conn.close()
    print(f"   {len(code_to_id)} stores in DB for {chain}")

    # Simple approach: try each price file, match store code from filename
    pf_to_try = price_files[:args.max_stores] if args.max_stores else price_files
    ok_p = 0
    for pf in pf_to_try:
        # Try to extract store code from filename (standard: PriceFull7290xxx-yyy-STORECODE-date-time.gz)
        m = re.search(r'-(\d+)-\d{8}-\d{4}', pf)
        store_code = m.group(1).lstrip("0") if m else None
        sid = code_to_id.get(store_code) if store_code else None
        if sid is None and len(code_to_id) == 1:
            sid = next(iter(code_to_id.values()))
        if sid is None:
            print(f"   ⚠ Cannot map {pf} to a store_id (code={store_code})")
            continue
        with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
            fp = Path(tmp.name)
        try:
            download_file(s, chain_id, pf, fp)
            if run_importer("import_pricesfull_stream.py",
                            ["--store_id", str(sid), "--file", str(fp), "--run_id", RUN_ID]):
                ok_p += 1
        except Exception as e:
            print(f"   FAIL {pf}: {e}")
        finally:
            fp.unlink(missing_ok=True)
    print(f"   prices imported: {ok_p}/{len(pf_to_try)}")

    # ── Promotions ───────────────────────────────────────────────
    if not args.skip_promos:
        pm_to_try = promo_files[:args.max_stores] if args.max_stores else promo_files
        ok_pr = 0
        for pf in pm_to_try:
            m = re.search(r'-(\d+)-\d{8}-\d{4}', pf)
            store_code = m.group(1).lstrip("0") if m else None
            sid = code_to_id.get(store_code) if store_code else None
            if sid is None and len(code_to_id) == 1:
                sid = next(iter(code_to_id.values()))
            if sid is None:
                continue
            with tempfile.NamedTemporaryFile(suffix=".gz", delete=False) as tmp:
                fp = Path(tmp.name)
            try:
                download_file(s, chain_id, pf, fp)
                if run_importer("import_promosfull_stream.py", ["--store_id", str(sid), "--file", str(fp)]):
                    ok_pr += 1
            except Exception as e:
                print(f"   FAIL {pf}: {e}")
            finally:
                fp.unlink(missing_ok=True)
        print(f"   promos imported: {ok_pr}/{len(pm_to_try)}")

    print(f"\nDone: {chain}")


if __name__ == "__main__":
    main()
