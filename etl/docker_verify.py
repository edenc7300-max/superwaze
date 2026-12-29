"""
docker_verify.py — Runs inside Docker container on docker_default network.
Performs Steps A, B, C, D of the verification loop.
"""
import json, re, sys, random, gzip, io, os, time
from datetime import datetime, timezone, timedelta
from decimal import Decimal
from pathlib import Path
import psycopg
import requests
import urllib3
urllib3.disable_warnings()

DB = "host=postgres port=5432 dbname=superwaze user=postgres password=postgres"
PP_BASE = "https://url.publishedprices.co.il"
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
NOW = datetime.now(timezone.utc)
STALE_HOURS = 26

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
        raise RuntimeError("No CSRF token on login page")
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

def store_codes_from_price_files(files):
    rx = re.compile(r"^PriceFull\d+-\d+-(\d+)-\d+-\d+\.", re.I)
    codes = set()
    for f in files:
        m = rx.match(f)
        if m:
            codes.add(m.group(1).lstrip("0") or "0")
    return codes

def store_codes_from_stores_file(files):
    rx = re.compile(r"^Stores\d+-\d+-(\d+)-\d+-\d+\.", re.I)
    codes = set()
    for f in files:
        m = rx.match(f)
        if m:
            codes.add(m.group(1).lstrip("0") or "0")
    return codes

def db_branch_codes(chain_code):
    rows = db_query("""
        SELECT s.branch_code FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s AND s.is_active
    """, (chain_code,))
    return {(r[0] or "").lstrip("0") or "0" for r in rows}

def db_store_id(chain_code, branch_code):
    rows = db_query("""
        SELECT s.store_id FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s AND (s.branch_code = %s OR s.branch_code = %s)
          AND s.is_active LIMIT 1
    """, (chain_code, branch_code, branch_code.lstrip("0") or "0"))
    return rows[0][0] if rows else None

def db_prices_for_store(store_id):
    rows = db_query("""
        SELECT p.barcode, spl.price
        FROM store_prices_latest spl JOIN products p ON p.product_id = spl.product_id
        WHERE spl.store_id = %s
    """, (store_id,))
    return {r[0]: Decimal(str(r[1])) for r in rows}

def parse_pricefull(raw_bytes, max_rows=3000):
    """Parse PriceFull XML/GZ, return list of (barcode, name, price)."""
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

def main():
    findings = {"MISSING": [], "EXTRA": [], "MISMATCHED": [], "STALE": [], "UNRESOLVED": []}
    summary = {}

    # ── STEP D: Staleness ─────────────────────────────────────
    print("\n=== STEP D: Staleness Check ===")
    etl_rows = db_query("""
        SELECT chain_code, last_etl_success_at, last_etl_item_count, status
        FROM store_chains
        WHERE status IN ('supported', 'partial')
        ORDER BY chain_code
    """)
    for chain_code, last_at, item_count, status in etl_rows:
        if last_at is None:
            if status == "supported":
                findings["STALE"].append({"chain": chain_code, "reason": "never imported", "age_hours": None})
                print(f"  STALE {chain_code}: never imported (status=supported)")
            continue
        age = (NOW - last_at).total_seconds() / 3600
        if age > STALE_HOURS:
            findings["STALE"].append({
                "chain": chain_code, "reason": f"{age:.1f}h since last ETL",
                "last_etl": str(last_at), "age_hours": round(age, 1)
            })
            print(f"  STALE {chain_code}: {age:.1f}h old")
        else:
            print(f"  ok    {chain_code}: {age:.1f}h old")

    # ── STEPS A+B+C: publishedprices chains ──────────────────
    print("\n=== STEPS A+B+C: publishedprices feed vs DB ===")
    for chain_code, username in PP_ACCOUNTS.items():
        print(f"\n[{chain_code}] Logging in as '{username}' ...")
        try:
            sess = pp_login(username)
            files = pp_list_files(sess)
        except Exception as e:
            print(f"  ERROR: {e}")
            findings["UNRESOLVED"].append({"chain": chain_code, "issue": str(e)})
            continue

        feed_codes = store_codes_from_price_files(files)
        # Also count unique store codes from Stores files for completeness
        stores_codes_in_feed = store_codes_from_stores_file(files)
        db_codes = db_branch_codes(chain_code)

        # Total unique products in feed (count distinct barcodes across all stores)
        price_files_all = sorted([f for f in files if re.match(r"^PriceFull", f, re.I)], reverse=True)
        stores_files_all = sorted([f for f in files if re.match(r"^Stores", f, re.I)], reverse=True)

        missing_in_db = feed_codes - db_codes
        extra_in_db   = db_codes - feed_codes

        print(f"  Feed: {len(feed_codes)} store codes with price files, {len(stores_codes_in_feed)} in stores file, {len(files)} total files")
        print(f"  DB:   {len(db_codes)} active branch codes")
        if missing_in_db:
            print(f"  MISSING in DB ({len(missing_in_db)}): {sorted(missing_in_db)[:20]}")
            findings["MISSING"].append({
                "chain": chain_code, "category": "branches_with_price_files",
                "count": len(missing_in_db),
                "ids": sorted(missing_in_db)[:50]
            })
        if extra_in_db:
            print(f"  EXTRA in DB ({len(extra_in_db)}): {sorted(extra_in_db)[:20]}")
            findings["EXTRA"].append({
                "chain": chain_code, "category": "branches_no_price_file_in_feed",
                "count": len(extra_in_db),
                "ids": sorted(extra_in_db)[:50]
            })

        # ── Step C: correctness sampling ─────────────────────
        common = feed_codes & db_codes
        sampled_items = 0; miss_prod = 0; mismatch = 0
        mismatch_examples = []

        if common and price_files_all:
            # Pick a store from the middle of sorted list (rotates each iteration)
            sample_store = sorted(common)[len(common) // 2]
            # Find price file for this store
            rx_store = re.compile(rf"^PriceFull\d+-\d+-0*{re.escape(sample_store)}-\d+-\d+\.", re.I)
            store_files = [f for f in price_files_all if rx_store.match(f)]
            if not store_files:
                store_files = [price_files_all[0]]

            store_file = store_files[0]
            store_id = db_store_id(chain_code, sample_store)
            print(f"  Correctness sample: store_code={sample_store} store_id={store_id} file={store_file}")

            try:
                r = sess.get(PP_BASE + "/file/d/" + store_file, timeout=120)
                r.raise_for_status()
                raw = r.content
                if store_file.endswith(".gz"):
                    raw = gzip.decompress(raw)
                feed_items = parse_pricefull(raw, max_rows=3000)
                print(f"  Parsed {len(feed_items)} items from feed file")

                # 5% sample (min 100)
                n = max(int(len(feed_items) * 0.05), min(100, len(feed_items)))
                sample = random.sample(feed_items, min(n, len(feed_items)))
                sampled_items = len(sample)

                db_prices = db_prices_for_store(store_id) if store_id else {}
                for barcode, name, feed_price in sample:
                    db_p = db_prices.get(barcode)
                    if db_p is None:
                        miss_prod += 1
                    elif abs(db_p - feed_price) > Decimal("0.01"):
                        mismatch += 1
                        mismatch_examples.append({
                            "barcode": barcode, "name": name,
                            "db_price": str(db_p), "feed_price": str(feed_price)
                        })

                miss_pct = 100 * miss_prod / sampled_items if sampled_items else 0
                mism_pct = 100 * mismatch / sampled_items if sampled_items else 0
                print(f"  Sample={sampled_items}: missing_in_db={miss_prod} ({miss_pct:.1f}%), "
                      f"price_mismatches={mismatch} ({mism_pct:.1f}%)")

                if miss_prod > 0:
                    findings["MISSING"].append({
                        "chain": chain_code, "category": "products_not_in_db",
                        "store_id": store_id, "count": miss_prod,
                        "pct_of_sample": round(miss_pct, 1)
                    })
                if mismatch > 0:
                    findings["MISMATCHED"].append({
                        "chain": chain_code, "store_id": store_id,
                        "count": mismatch, "examples": mismatch_examples[:5]
                    })

            except Exception as e:
                print(f"  ERROR in correctness sampling: {e}")
                findings["UNRESOLVED"].append({"chain": chain_code, "issue": f"Sampling failed: {e}"})
        else:
            print(f"  No common stores or no price files — skipping correctness sampling")

        summary[chain_code] = {
            "feed_price_store_codes": len(feed_codes),
            "feed_stores_file_codes": len(stores_codes_in_feed),
            "db_active_branches": len(db_codes),
            "missing_branches": len(missing_in_db),
            "extra_branches": len(extra_in_db),
            "correctness_sampled": sampled_items,
            "missing_products_in_sample": miss_prod,
            "price_mismatches": mismatch,
        }

    # ── Final report ─────────────────────────────────────────
    print("\n" + "=" * 60)
    print("ITERATION 1 — FINAL FINDINGS REPORT")
    print("=" * 60)
    print(f"Run at: {NOW.isoformat()}")

    for cat, items in findings.items():
        print(f"\n{cat} ({len(items)}):")
        for f in items:
            print(f"  {f}")

    print("\nSUMMARY TABLE:")
    hdr = f"{'Chain':<20} {'FeedPriceSt':>11} {'FeedStoresSt':>12} {'DB':>6} {'MissBranch':>10} {'ExtraBranch':>11} {'Sampled':>8} {'MissProd':>9} {'Mismatch':>9}"
    print(hdr)
    for code, s in sorted(summary.items()):
        print(f"  {code:<18} {s['feed_price_store_codes']:>11} {s['feed_stores_file_codes']:>12} "
              f"{s['db_active_branches']:>6} {s['missing_branches']:>10} {s['extra_branches']:>11} "
              f"{s['correctness_sampled']:>8} {s['missing_products_in_sample']:>9} {s['price_mismatches']:>9}")

    out = "/tmp/verify_findings.json"
    with open(out, "w") as fp:
        json.dump({"findings": findings, "summary": summary,
                   "run_at": NOW.isoformat()}, fp, ensure_ascii=False, indent=2)
    print(f"\nFindings JSON: {out}")

if __name__ == "__main__":
    main()
