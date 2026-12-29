"""
verify_loop.py  —  SuperWaze Data Completeness & Correctness Verifier
Iteration 1: Steps A (ground truth), B (completeness diff), C (correctness sample), D (staleness)
"""
import json, os, re, sys, time, random, warnings
from datetime import datetime, timezone, timedelta
from decimal import Decimal
from pathlib import Path
import gzip, io, tempfile

import psycopg
import requests, urllib3
urllib3.disable_warnings()

DB = os.getenv("SUPERWAZE_DB", "postgresql://postgres:postgres@localhost:5432/superwaze")
PP_BASE = "https://url.publishedprices.co.il"
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
NOW = datetime.now(timezone.utc)
STALE_HOURS = 26  # flag if last ETL > 26h ago (allows daily cadence + 2h buffer)

# -----------------------------------------------------------
# DB helpers
# -----------------------------------------------------------
def db_conn():
    return psycopg.connect(DB)

def query(sql, params=()):
    with db_conn() as conn:
        cur = conn.cursor()
        cur.execute(sql, params)
        return cur.fetchall()

# -----------------------------------------------------------
# Step A: publishedprices feed — list files, count store codes
# -----------------------------------------------------------
PP_ACCOUNTS = {
    "YOCHANANOF": "yohananof",
    "TIV_TAAM":   "TivTaam",
    "OSHAR_AD":   "osherad",
    "RAMI_LEVY":  "RamiLevi",
    "FRESHMARKET":    "freshmarket",
    "KESHEET_TEAMIM": "Keshet",
    "STOP_MARKET":    "Stop_Market",
    "SUPER_YUDA":     "superyuda",
    "DOR_ALON":       "doralon",
}

def pp_login(username: str) -> requests.Session:
    s = requests.Session(); s.verify = False; s.headers["User-Agent"] = UA
    r = s.get(PP_BASE + "/login", timeout=30)
    tok = re.search(r'name="csrftoken" content="([^"]+)"', r.text)
    if not tok:
        raise RuntimeError("Could not get CSRF token from publishedprices login page")
    tok = tok.group(1)
    s.post(PP_BASE + "/login/user",
           data={"username": username, "password": username, "r": "", "csrftoken": tok},
           headers={"X-CSRFToken": tok}, timeout=30)
    fp = s.get(PP_BASE + "/file", timeout=30)
    m = re.search(r'name="csrftoken" content="([^"]+)"', fp.text)
    if not m:
        raise RuntimeError(f"Login failed for {username} — couldn't find CSRF after login")
    s._csrf = m.group(1)
    return s

def pp_list_files(s: requests.Session) -> list[str]:
    d = s.post(PP_BASE + "/file/json/dir",
               headers={"X-CSRFToken": s._csrf},
               data={"sEcho": 1, "iColumns": 7, "iDisplayStart": 0,
                     "iDisplayLength": 100000, "csrftoken": s._csrf, "cd": "/"},
               timeout=90)
    return [x.get("name","") for x in d.json().get("aaData", []) if x.get("name")]

def pp_store_codes_from_files(files: list[str]) -> set[str]:
    """Extract unique store codes from PriceFull filenames."""
    rx = re.compile(r"^PriceFull\d+-\d+-(\d+)-\d+-\d+\.", re.I)
    codes = set()
    for f in files:
        m = rx.match(f)
        if m:
            codes.add(m.group(1).lstrip("0") or "0")
    return codes

def pp_download_file(s: requests.Session, name: str) -> bytes:
    r = s.get(PP_BASE + "/file/d/" + name, timeout=120)
    r.raise_for_status()
    return r.content

# -----------------------------------------------------------
# Parse price file — yield (barcode, price)
# -----------------------------------------------------------
def parse_pricefull_sample(raw: bytes, max_rows=2000) -> list[tuple]:
    """Parse a PriceFull gz/xml and return up to max_rows (barcode, name, price) tuples."""
    for enc in ("utf-8", "windows-1255", "iso-8859-8"):
        try:
            text = raw.decode(enc)
            if text.startswith("<?xml"):
                text = text[text.index("?>") + 2:]
            data = io.BytesIO(text.encode("utf-8"))
            break
        except (UnicodeDecodeError, ValueError):
            continue
    else:
        data = io.BytesIO(raw)

    from lxml import etree
    items = []
    ctx = etree.iterparse(data, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag = (el.tag.lower() if isinstance(el.tag, str) else "")
        if not (tag.endswith("product") or tag.endswith("item")):
            el.clear(); continue
        barcode = ""
        for k in ("ItemCode", "Barcode", "barCode", "Code"):
            x = el.find(k)
            if x is not None and (x.text or "").strip():
                barcode = x.text.strip(); break
        name = ""
        for k in ("ItemName", "Name", "itemName", "ItemNm"):
            x = el.find(k)
            if x is not None and (x.text or "").strip():
                name = x.text.strip(); break
        price_s = ""
        for k in ("ItemPrice", "Price", "itemPrice"):
            x = el.find(k)
            if x is not None and (x.text or "").strip():
                price_s = x.text.strip(); break
        el.clear()
        if not barcode or not price_s:
            continue
        try:
            price = Decimal(price_s)
        except Exception:
            continue
        items.append((barcode, name, price))
        if len(items) >= max_rows:
            break
    return items

# -----------------------------------------------------------
# Step B: DB side counts
# -----------------------------------------------------------
def db_branch_codes(chain_code: str) -> set[str]:
    rows = query("""
        SELECT s.branch_code FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s AND s.is_active
    """, (chain_code,))
    return {(r[0] or "").lstrip("0") or "0" for r in rows}

def db_prices_for_store(store_id: int) -> dict[str, Decimal]:
    rows = query("""
        SELECT p.barcode, spl.price
        FROM store_prices_latest spl JOIN products p ON p.product_id = spl.product_id
        WHERE spl.store_id = %s
    """, (store_id,))
    return {r[0]: r[1] for r in rows}

def db_store_id_by_branch_code(chain_code: str, branch_code: str):
    rows = query("""
        SELECT s.store_id FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s AND (s.branch_code = %s OR s.branch_code = %s)
          AND s.is_active
        LIMIT 1
    """, (chain_code, branch_code, branch_code.lstrip("0") or "0"))
    return rows[0][0] if rows else None

# -----------------------------------------------------------
# Main verification
# -----------------------------------------------------------
def main():
    findings = {
        "MISSING": [],
        "EXTRA": [],
        "MISMATCHED": [],
        "STALE": [],
        "UNRESOLVED": [],
    }

    chains_to_check = list(PP_ACCOUNTS.keys())  # publishedprices chains
    summary = {}

    # ── Step D (staleness) from DB alone ─────────────────────────
    print("\n═══ STEP D — Staleness Check ═══")
    etl_rows = query("""
        SELECT chain_code, last_etl_success_at, last_etl_item_count, status
        FROM store_chains WHERE chain_code = ANY(%s)
    """, (chains_to_check,))
    for chain_code, last_at, item_count, status in etl_rows:
        if status not in ("supported",):
            continue
        if last_at is None:
            findings["STALE"].append({
                "chain": chain_code, "reason": "never imported",
                "last_etl": None, "age_hours": None
            })
        else:
            age = (NOW - last_at).total_seconds() / 3600
            if age > STALE_HOURS:
                findings["STALE"].append({
                    "chain": chain_code,
                    "reason": f"last ETL {age:.1f}h ago (threshold {STALE_HOURS}h)",
                    "last_etl": str(last_at), "age_hours": round(age, 1)
                })
                print(f"  STALE {chain_code}: {age:.1f}h since last ETL")
            else:
                print(f"  OK    {chain_code}: {age:.1f}h since last ETL")

    # Also check Shufersal separately
    sh_rows = query("SELECT last_etl_success_at FROM store_chains WHERE chain_code='SHUFERSAL'")
    if sh_rows and sh_rows[0][0]:
        age = (NOW - sh_rows[0][0]).total_seconds() / 3600
        label = "STALE" if age > STALE_HOURS else "OK"
        if age > STALE_HOURS:
            findings["STALE"].append({
                "chain": "SHUFERSAL", "reason": f"{age:.1f}h since last ETL",
                "last_etl": str(sh_rows[0][0]), "age_hours": round(age, 1)
            })
        print(f"  {label}  SHUFERSAL: {age:.1f}h since last ETL")

    # ── Steps A + B: publishedprices chains ──────────────────────
    print("\n═══ STEPS A + B — Feed vs DB Completeness (publishedprices chains) ═══")
    for chain_code in chains_to_check:
        username = PP_ACCOUNTS[chain_code]
        print(f"\n  [{chain_code}] Logging in as '{username}' ...")
        try:
            sess = pp_login(username)
            files = pp_list_files(sess)
        except Exception as e:
            print(f"    ❌ Login/listing failed: {e}")
            findings["UNRESOLVED"].append({"chain": chain_code, "issue": f"Feed access failed: {e}"})
            continue

        feed_store_codes = pp_store_codes_from_files(files)
        db_codes = db_branch_codes(chain_code)

        price_files = sorted([f for f in files if re.match(r"PriceFull", f, re.I)], reverse=True)
        stores_files = sorted([f for f in files if re.match(r"Stores", f, re.I)], reverse=True)

        print(f"    Feed: {len(feed_store_codes)} store codes with price files, {len(files)} total files")
        print(f"    DB:   {len(db_codes)} active branches")

        missing_in_db = feed_store_codes - db_codes
        extra_in_db   = db_codes - feed_store_codes

        if missing_in_db:
            findings["MISSING"].append({
                "chain": chain_code, "category": "branches",
                "count": len(missing_in_db),
                "ids": sorted(missing_in_db)[:50]
            })
            print(f"    MISSING branches in DB: {sorted(missing_in_db)[:20]}")
        if extra_in_db:
            findings["EXTRA"].append({
                "chain": chain_code, "category": "branches",
                "count": len(extra_in_db),
                "ids": sorted(extra_in_db)[:50]
            })
            print(f"    EXTRA branches in DB (not in price feed): {sorted(extra_in_db)[:20]}")

        # ── Step C: Correctness sampling ──────────────────────────
        # Pick 1 store code from feed intersection for sampling
        common = feed_store_codes & db_codes
        if not common or not price_files:
            print(f"    ⚠  No common stores or no price files — skipping correctness sampling")
            summary[chain_code] = {"feed_stores": len(feed_store_codes), "db_stores": len(db_codes),
                                   "missing_branches": len(missing_in_db), "extra_branches": len(extra_in_db),
                                   "sampled_items": 0}
            continue

        # Find the price file for a sample store
        sample_code = sorted(common)[len(common) // 2]  # pick middle to rotate
        rx_store = re.compile(rf"^PriceFull\d+-\d+-0*{re.escape(sample_code)}-\d+-\d+\.", re.I)
        store_price_files = [f for f in price_files if rx_store.match(f)]
        if not store_price_files:
            # try any price file
            store_price_files = [price_files[0]]

        sample_file = store_price_files[0]
        store_id = db_store_id_by_branch_code(chain_code, sample_code)

        print(f"    Correctness sampling: store_code={sample_code}, store_id={store_id}, file={sample_file}")

        try:
            raw = pp_download_file(sess, sample_file)
            # If gz, decompress first for parser
            if sample_file.endswith(".gz"):
                raw = gzip.decompress(raw)
            feed_items = parse_pricefull_sample(raw, max_rows=3000)
        except Exception as e:
            print(f"    ❌ Download/parse error for {sample_file}: {e}")
            findings["UNRESOLVED"].append({"chain": chain_code, "issue": f"Price file download failed: {e}"})
            summary[chain_code] = {"feed_stores": len(feed_store_codes), "db_stores": len(db_codes),
                                   "missing_branches": len(missing_in_db), "extra_branches": len(extra_in_db),
                                   "sampled_items": 0}
            continue

        if store_id:
            db_prices = db_prices_for_store(store_id)
        else:
            db_prices = {}
            print(f"    ⚠  store_id not found for branch_code={sample_code} — price comparison skipped")

        # Compare 5% sample (or max 200 records for speed)
        sample_size = max(int(len(feed_items) * 0.05), min(200, len(feed_items)))
        sample = random.sample(feed_items, min(sample_size, len(feed_items)))
        mismatched = []; missing_prod = []
        for barcode, name, feed_price in sample:
            db_price = db_prices.get(barcode)
            if db_price is None:
                missing_prod.append(barcode)
            elif abs(db_price - feed_price) > Decimal("0.01"):
                mismatched.append({
                    "barcode": barcode, "product": name,
                    "db": str(db_price), "feed": str(feed_price),
                    "diff": str(abs(db_price - feed_price))
                })

        missing_pct = 100 * len(missing_prod) / len(sample) if sample else 0
        mismatch_pct = 100 * len(mismatched) / len(sample) if sample else 0

        print(f"    Sampled {len(sample)} items: {len(missing_prod)} missing in DB ({missing_pct:.1f}%), "
              f"{len(mismatched)} price mismatches ({mismatch_pct:.1f}%)")

        if missing_prod:
            findings["MISSING"].append({
                "chain": chain_code, "category": "products_in_sample",
                "store_id": store_id, "count": len(missing_prod),
                "sample_barcodes": missing_prod[:10]
            })
        if mismatched:
            findings["MISMATCHED"].append({
                "chain": chain_code, "store_id": store_id,
                "count": len(mismatched), "examples": mismatched[:5]
            })

        summary[chain_code] = {
            "feed_stores": len(feed_store_codes),
            "db_stores": len(db_codes),
            "missing_branches": len(missing_in_db),
            "extra_branches": len(extra_in_db),
            "sampled_items": len(sample),
            "missing_products_in_sample": len(missing_prod),
            "mismatched_prices": len(mismatched),
        }

    # ── Print final report ─────────────────────────────────────
    print("\n" + "═"*60)
    print("ITERATION 1 VERIFICATION REPORT")
    print("═"*60)
    print(f"\n  Run at: {NOW.isoformat()}")
    print(f"\n  STALE ({len(findings['STALE'])} chains):")
    for f in findings["STALE"]:
        print(f"    {f['chain']}: {f['reason']}")

    print(f"\n  MISSING ({len(findings['MISSING'])} findings):")
    for f in findings["MISSING"]:
        print(f"    [{f['chain']}] {f['category']}: {f['count']} records  {f.get('ids',f.get('sample_barcodes',''))[:5]}")

    print(f"\n  EXTRA ({len(findings['EXTRA'])} findings):")
    for f in findings["EXTRA"]:
        print(f"    [{f['chain']}] {f['category']}: {f['count']} records  {f.get('ids','')[:5]}")

    print(f"\n  MISMATCHED ({len(findings['MISMATCHED'])} findings):")
    for f in findings["MISMATCHED"]:
        print(f"    [{f['chain']}] store_id={f['store_id']}: {f['count']} price mismatches")
        for ex in f.get("examples", [])[:3]:
            print(f"      barcode={ex['barcode']} db={ex['db']} feed={ex['feed']}")

    print(f"\n  UNRESOLVED ({len(findings['UNRESOLVED'])} findings):")
    for f in findings["UNRESOLVED"]:
        print(f"    [{f['chain']}] {f['issue']}")

    print("\n  COMPLETENESS SUMMARY:")
    for code, s in summary.items():
        print(f"    {code:20s}  feed={s['feed_stores']} db={s['db_stores']} "
              f"miss_branches={s['missing_branches']} extra={s['extra_branches']} "
              f"sampled={s.get('sampled_items',0)} miss_prod={s.get('missing_products_in_sample',0)} "
              f"mismatch={s.get('mismatched_prices',0)}")

    # Save findings as JSON
    out = Path(__file__).parent / "verify_findings_iter1.json"
    with open(out, "w", encoding="utf-8") as fp:
        json.dump({"findings": findings, "summary": summary, "run_at": NOW.isoformat()},
                  fp, ensure_ascii=False, indent=2)
    print(f"\n  Findings saved to: {out}")

if __name__ == "__main__":
    main()
