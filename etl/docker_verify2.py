"""
docker_verify2.py — Iteration 2
Goals:
  1. Fix correctness sampling (gzip magic-byte check, not filename extension)
  2. Investigate EXTRA branches: download StoresFull to see actual stores in feed
  3. Diagnose STOP_MARKET / SUPER_YUDA (what does the file listing actually return?)
  4. Run full correctness sample on supported chains (5%+ of prices)
"""
import json, re, sys, random, gzip, io, os, time
from datetime import datetime, timezone
from decimal import Decimal
import psycopg
import requests
import urllib3
urllib3.disable_warnings()

DB = "host=postgres port=5432 dbname=superwaze user=postgres password=postgres"
PP_BASE = "https://url.publishedprices.co.il"
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
NOW = datetime.now(timezone.utc)

PP_ACCOUNTS = {
    "YOCHANANOF":     "yohananof",
    "TIV_TAAM":       "TivTaam",
    "OSHAR_AD":       "osherad",
    "RAMI_LEVY":      "RamiLevi",
    "FRESHMARKET":    "freshmarket",
    "KESHEET_TEAMIM": "Keshet",
    "STOP_MARKET":    "Stop_Market",
    "SUPER_YUDA":     "superyuda",
    "DOR_ALON":       "doralon",
}

# Chains with actual data in DB to check correctness on
SUPPORTED_CHAINS = ["YOCHANANOF", "TIV_TAAM", "OSHAR_AD", "RAMI_LEVY"]

def db_query(sql, params=()):
    with psycopg.connect(DB) as conn:
        cur = conn.cursor()
        cur.execute(sql, params)
        return cur.fetchall()

def pp_login(username):
    s = requests.Session()
    s.verify = False
    s.headers["User-Agent"] = UA
    r = s.get(PP_BASE + "/login", timeout=30)
    tok = re.search(r'name="csrftoken" content="([^"]+)"', r.text)
    if not tok:
        raise RuntimeError("No CSRF token")
    tok = tok.group(1)
    s.post(PP_BASE + "/login/user",
           data={"username": username, "password": username, "r": "", "csrftoken": tok},
           headers={"X-CSRFToken": tok}, timeout=30)
    fp = s.get(PP_BASE + "/file", timeout=30)
    m = re.search(r'name="csrftoken" content="([^"]+)"', fp.text)
    if not m:
        raise RuntimeError(f"Login failed for {username}")
    s._csrf = m.group(1)
    return s

def pp_list_files(s):
    d = s.post(PP_BASE + "/file/json/dir",
               headers={"X-CSRFToken": s._csrf},
               data={"sEcho": 1, "iColumns": 7, "iDisplayStart": 0,
                     "iDisplayLength": 100000, "csrftoken": s._csrf, "cd": "/"},
               timeout=90)
    return [x.get("name", "") for x in d.json().get("aaData", []) if x.get("name")]

def pp_download(s, name):
    """Download file; returns raw bytes. Handles gzip correctly."""
    r = s.get(PP_BASE + "/file/d/" + name, timeout=120, stream=False)
    r.raise_for_status()
    raw = r.content
    # If server already decompressed via Content-Encoding, raw is plain XML.
    # Only call gzip.decompress if the bytes have the gzip magic header.
    if raw[:2] == b'\x1f\x8b':
        raw = gzip.decompress(raw)
    return raw

def store_codes_from_price_files(files):
    rx = re.compile(r"^PriceFull\d+-\d+-(\d+)-\d+-\d+\.", re.I)
    codes = set()
    for f in files:
        m = rx.match(f)
        if m:
            codes.add(m.group(1).lstrip("0") or "0")
    return codes

def parse_pricefull(raw_bytes, max_rows=3000):
    from lxml import etree
    for enc in ("utf-8", "windows-1255", "iso-8859-8"):
        try:
            text = raw_bytes.decode(enc)
            if text.startswith("<?xml"):
                text = text[text.index("?>") + 2:]
            data = io.BytesIO(text.encode("utf-8"))
            break
        except (UnicodeDecodeError, ValueError):
            continue
    else:
        data = io.BytesIO(raw_bytes)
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
            items.append((barcode, name, Decimal(price_s)))
        except Exception:
            continue
        if len(items) >= max_rows:
            break
    return items

def parse_storesfull(raw_bytes):
    """Parse StoresFull XML; return list of (store_code, store_name, city) tuples."""
    from lxml import etree
    for enc in ("utf-8", "windows-1255", "iso-8859-8"):
        try:
            text = raw_bytes.decode(enc)
            if text.startswith("<?xml"):
                text = text[text.index("?>") + 2:]
            data = io.BytesIO(text.encode("utf-8"))
            break
        except (UnicodeDecodeError, ValueError):
            continue
    else:
        data = io.BytesIO(raw_bytes)
    stores = []
    ctx = etree.iterparse(data, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag = (el.tag.lower() if isinstance(el.tag, str) else "")
        if not (tag.endswith("store") or tag.endswith("branch")):
            el.clear(); continue
        code = ""
        for k in ("StoreId", "StoreCode", "StoreNumber", "BranchCode", "storeId", "StoreID"):
            x = el.find(k)
            if x is not None and (x.text or "").strip():
                code = x.text.strip(); break
        name = ""
        for k in ("StoreName", "BranchName", "Name", "storeName"):
            x = el.find(k)
            if x is not None and (x.text or "").strip():
                name = x.text.strip(); break
        city = ""
        for k in ("City", "CityName"):
            x = el.find(k)
            if x is not None and (x.text or "").strip():
                city = x.text.strip(); break
        el.clear()
        if code:
            stores.append((code.lstrip("0") or "0", name, city))
    return stores

def db_branch_codes(chain_code):
    rows = db_query("""
        SELECT s.branch_code, s.branch_name, s.city, s.is_active FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s
    """, (chain_code,))
    return {(r[0] or "").lstrip("0") or "0": r for r in rows}

def db_store_id(chain_code, branch_code):
    rows = db_query("""
        SELECT s.store_id FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s AND (s.branch_code = %s OR s.branch_code = %s) AND s.is_active LIMIT 1
    """, (chain_code, branch_code, branch_code.lstrip("0") or "0"))
    return rows[0][0] if rows else None

def db_prices_for_store(store_id):
    rows = db_query("""
        SELECT p.barcode, spl.price
        FROM store_prices_latest spl JOIN products p ON p.product_id = spl.product_id
        WHERE spl.store_id = %s
    """, (store_id,))
    return {r[0]: Decimal(str(r[1])) for r in rows}

def main():
    findings = {"MISSING": [], "EXTRA": [], "MISMATCHED": [], "STALE": [], "UNRESOLVED": []}
    correctness_results = {}

    # ────────────────────────────────────────────────────────────
    print("\n=== DIAGNOSING STOP_MARKET / SUPER_YUDA ===")
    for chain_code in ["STOP_MARKET", "SUPER_YUDA"]:
        username = PP_ACCOUNTS[chain_code]
        try:
            sess = pp_login(username)
            # Raw file listing response for diagnosis
            d = sess.post(PP_BASE + "/file/json/dir",
                          headers={"X-CSRFToken": sess._csrf},
                          data={"sEcho": 1, "iColumns": 7, "iDisplayStart": 0,
                                "iDisplayLength": 100000, "csrftoken": sess._csrf, "cd": "/"},
                          timeout=90)
            print(f"  [{chain_code}] HTTP {d.status_code}, content-type={d.headers.get('Content-Type','?')}, "
                  f"len={len(d.content)}, body_start={d.text[:200]!r}")
        except Exception as e:
            print(f"  [{chain_code}] ERROR: {e}")
            findings["UNRESOLVED"].append({"chain": chain_code, "issue": str(e)})

    # ────────────────────────────────────────────────────────────
    print("\n=== INVESTIGATING EXTRA BRANCHES (YOCHANANOF, OSHAR_AD) ===")
    for chain_code in ["YOCHANANOF", "OSHAR_AD"]:
        username = PP_ACCOUNTS[chain_code]
        print(f"\n[{chain_code}] Logging in as '{username}' ...")
        try:
            sess = pp_login(username)
            files = pp_list_files(sess)
        except Exception as e:
            print(f"  ERROR: {e}")
            continue

        feed_price_codes = store_codes_from_price_files(files)
        db_all = db_branch_codes(chain_code)
        db_active_codes = {k for k, v in db_all.items() if v[3]}  # is_active
        extra = db_active_codes - feed_price_codes

        print(f"  EXTRA active branches (no price file): {sorted(extra)}")

        # Download StoresFull to check which codes appear in the official stores list
        stores_files = sorted([f for f in files if re.match(r"^Stores", f, re.I)], reverse=True)
        print(f"  Stores files in feed: {stores_files[:5]}")

        if stores_files:
            sf = stores_files[0]
            print(f"  Downloading StoresFull: {sf}")
            raw = pp_download(sess, sf)
            print(f"  Raw bytes: {len(raw)}, starts: {raw[:60]!r}")
            feed_stores = parse_storesfull(raw)
            feed_store_codes_from_xml = {s[0] for s in feed_stores}
            print(f"  StoresFull XML has {len(feed_stores)} stores: {sorted(feed_store_codes_from_xml)[:20]}")

            for code in sorted(extra):
                db_row = db_all.get(code, (None,)*4)
                in_feed_xml = code in feed_store_codes_from_xml
                print(f"    branch_code={code} db_name={db_row[1]} city={db_row[2]} "
                      f"in_feed_xml={in_feed_xml}")
                if not in_feed_xml:
                    findings["EXTRA"].append({
                        "chain": chain_code, "branch_code": code,
                        "db_name": db_row[1], "db_city": db_row[2],
                        "status": "NOT_IN_FEED_STORESFULL",
                        "action": "mark_inactive"
                    })
                else:
                    findings["EXTRA"].append({
                        "chain": chain_code, "branch_code": code,
                        "db_name": db_row[1], "db_city": db_row[2],
                        "status": "IN_FEED_STORESFULL_BUT_NO_PRICE_FILE",
                        "action": "leave_active_no_prices"
                    })
        else:
            print(f"  No Stores files in feed listing")
            for code in sorted(extra):
                db_row = db_all.get(code, (None,)*4)
                print(f"    branch_code={code} db_name={db_row[1]} city={db_row[2]}")
                if code in ("YOH-ASH-01", "OSH-ASH-01") or not code.isdigit():
                    findings["EXTRA"].append({
                        "chain": chain_code, "branch_code": code,
                        "status": "SEED_OR_TEST_DATA", "action": "mark_inactive"
                    })

    # ────────────────────────────────────────────────────────────
    print("\n=== STEP C: CORRECTNESS SAMPLING (FIXED) — supported chains ===")
    for chain_code in SUPPORTED_CHAINS:
        username = PP_ACCOUNTS[chain_code]
        print(f"\n[{chain_code}] ...")
        try:
            sess = pp_login(username)
            files = pp_list_files(sess)
        except Exception as e:
            print(f"  ERROR: {e}")
            continue

        feed_codes = store_codes_from_price_files(files)
        db_all = db_branch_codes(chain_code)
        db_active = {k for k, v in db_all.items() if v[3]}
        common = feed_codes & db_active

        if not common:
            print(f"  No common stores")
            continue

        price_files_sorted = sorted([f for f in files if re.match(r"^PriceFull", f, re.I)], reverse=True)
        total_sampled = 0; total_missing = 0; total_mismatch = 0; mismatch_examples = []

        # Sample up to 3 different stores for better coverage
        sample_stores = sorted(common)
        step = max(1, len(sample_stores) // 3)
        selected_stores = [sample_stores[0], sample_stores[step], sample_stores[min(2*step, len(sample_stores)-1)]]

        for sample_store in selected_stores:
            rx_store = re.compile(rf"^PriceFull\d+-\d+-0*{re.escape(sample_store)}-\d+-\d+\.", re.I)
            store_files = [f for f in price_files_sorted if rx_store.match(f)]
            if not store_files:
                continue
            store_file = store_files[0]
            store_id = db_store_id(chain_code, sample_store)
            if not store_id:
                print(f"  store_code={sample_store} has no store_id in DB — skipping")
                continue

            print(f"  Sampling store_code={sample_store} store_id={store_id} file={store_file}")
            try:
                raw = pp_download(sess, store_file)
                is_gz = raw[:2] == b'\x1f\x8b'
                print(f"    raw bytes={len(raw)}, starts with gzip={is_gz}, first60={raw[:60]!r}")
                feed_items = parse_pricefull(raw, max_rows=3000)
                print(f"    Parsed {len(feed_items)} items from feed")
            except Exception as e:
                print(f"    ERROR downloading/parsing: {e}")
                continue

            if not feed_items:
                print(f"    WARNING: 0 items parsed — checking raw structure")
                # Print first 500 bytes to understand the XML
                print(f"    First 500 bytes: {raw[:500]!r}")
                continue

            db_prices = db_prices_for_store(store_id)
            n_sample = max(int(len(feed_items) * 0.05), min(200, len(feed_items)))
            sample = random.sample(feed_items, min(n_sample, len(feed_items)))

            miss = sum(1 for bc, _, _ in sample if bc not in db_prices)
            mism = [(bc, nm, fp, db_prices[bc]) for bc, nm, fp in sample
                    if bc in db_prices and abs(db_prices[bc] - fp) > Decimal("0.01")]

            total_sampled += len(sample)
            total_missing += miss
            total_mismatch += len(mism)
            mismatch_examples.extend(mism[:3])

            print(f"    sample={len(sample)} miss={miss} mismatch={len(mism)}")

        correctness_results[chain_code] = {
            "total_sampled": total_sampled,
            "missing_in_db": total_missing,
            "price_mismatches": total_mismatch,
            "examples": [{"barcode": b, "name": n, "feed": str(f), "db": str(d)}
                          for b, n, f, d in mismatch_examples[:5]]
        }
        if total_mismatch > 0:
            findings["MISMATCHED"].append({
                "chain": chain_code,
                "count": total_mismatch,
                "examples": correctness_results[chain_code]["examples"]
            })
        if total_missing > 0 and total_sampled > 0:
            pct = 100 * total_missing / total_sampled
            if pct > 5:  # more than 5% missing is significant
                findings["MISSING"].append({
                    "chain": chain_code, "category": "products_in_correctness_sample",
                    "count": total_missing, "pct": round(pct, 1),
                    "sampled": total_sampled
                })

    # ────────────────────────────────────────────────────────────
    print("\n" + "=" * 60)
    print("ITERATION 2 — REPORT")
    print("=" * 60)
    print(f"Run at: {NOW.isoformat()}")

    for cat, items in findings.items():
        print(f"\n{cat} ({len(items)}):")
        for f in items:
            print(f"  {f}")

    print("\nCORRECTNESS SAMPLING:")
    for chain, r in correctness_results.items():
        pct_miss = 100 * r["missing_in_db"] / r["total_sampled"] if r["total_sampled"] else 0
        pct_mism = 100 * r["price_mismatches"] / r["total_sampled"] if r["total_sampled"] else 0
        print(f"  {chain:<20} sampled={r['total_sampled']} missing={r['missing_in_db']} ({pct_miss:.1f}%) "
              f"mismatch={r['price_mismatches']} ({pct_mism:.1f}%)")

    out = "/tmp/verify_findings_iter2.json"
    with open(out, "w") as fp:
        json.dump({"findings": findings, "correctness": correctness_results,
                   "run_at": NOW.isoformat()}, fp, ensure_ascii=False, indent=2)
    print(f"\nSaved: {out}")

if __name__ == "__main__":
    main()
