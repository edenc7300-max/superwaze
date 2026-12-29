"""
docker_verify3.py — Iteration 3
Fixes applied:
  1. StoresFull parser: UTF-16 LE support
  2. PriceFull parser: BOM stripping + direct BytesIO fallback
  3. db_store_id: LTRIM(branch_code,'0') = %s to match regardless of padding
  4. EXTRA branch investigation with correct StoresFull parser
  5. Correctness sampling with fixed parser + corrected lookup
"""
import json, re, sys, random, gzip, io
from datetime import datetime, timezone
from decimal import Decimal
import psycopg, requests, urllib3
urllib3.disable_warnings()
from lxml import etree

DB = "host=postgres port=5432 dbname=superwaze user=postgres password=postgres"
PP_BASE = "https://url.publishedprices.co.il"
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
NOW = datetime.now(timezone.utc)

PP_ACCOUNTS = {
    "YOCHANANOF":     "yohananof",
    "TIV_TAAM":       "TivTaam",
    "OSHAR_AD":       "osherad",
    "RAMI_LEVY":      "RamiLevi",
}

def db_query(sql, params=()):
    with psycopg.connect(DB) as conn:
        cur = conn.cursor()
        cur.execute(sql, params)
        return cur.fetchall()

def pp_login(username):
    s = requests.Session(); s.verify = False; s.headers["User-Agent"] = UA
    r = s.get(PP_BASE + "/login", timeout=30)
    tok = re.search(r'name="csrftoken" content="([^"]+)"', r.text).group(1)
    s.post(PP_BASE + "/login/user",
           data={"username": username, "password": username, "r": "", "csrftoken": tok},
           headers={"X-CSRFToken": tok}, timeout=30)
    fp = s.get(PP_BASE + "/file", timeout=30)
    s._csrf = re.search(r'name="csrftoken" content="([^"]+)"', fp.text).group(1)
    return s

def pp_list_files(s):
    d = s.post(PP_BASE + "/file/json/dir",
               headers={"X-CSRFToken": s._csrf},
               data={"sEcho": 1, "iColumns": 7, "iDisplayStart": 0,
                     "iDisplayLength": 100000, "csrftoken": s._csrf, "cd": "/"},
               timeout=90)
    return [x.get("name", "") for x in d.json().get("aaData", []) if x.get("name")]

def pp_download(s, name):
    r = s.get(PP_BASE + "/file/d/" + name, timeout=120)
    r.raise_for_status()
    raw = r.content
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

def bytes_to_xml_stream(raw):
    """Convert raw bytes to BytesIO suitable for lxml, handling all encoding variants."""
    # UTF-16 LE/BE (common in Israeli chains)
    if raw[:2] == b'\xff\xfe':
        text = raw.decode("utf-16-le", errors="replace")
        if text.startswith('﻿'):
            text = text[1:]
        return io.BytesIO(text.encode("utf-8"))
    if raw[:2] == b'\xfe\xff':
        text = raw.decode("utf-16-be", errors="replace")
        if text.startswith('﻿'):
            text = text[1:]
        return io.BytesIO(text.encode("utf-8"))
    # UTF-8 BOM
    if raw[:3] == b'\xef\xbb\xbf':
        raw = raw[3:]
    # Try encoding fallbacks
    for enc in ("utf-8", "windows-1255", "iso-8859-8"):
        try:
            text = raw.decode(enc)
            if text.startswith("<?xml"):
                text = text[text.index("?>") + 2:]
            return io.BytesIO(text.encode("utf-8"))
        except (UnicodeDecodeError, ValueError):
            continue
    return io.BytesIO(raw)

def parse_pricefull(raw_bytes, max_rows=3000):
    data = bytes_to_xml_stream(raw_bytes)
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
        while el.getprevious() is not None:
            del el.getparent()[0]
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
    data = bytes_to_xml_stream(raw_bytes)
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
        while el.getprevious() is not None:
            del el.getparent()[0]
        if code:
            stores.append((code.lstrip("0") or "0", code, name, city))
    return stores

def db_active_branch_codes(chain_code):
    rows = db_query("""
        SELECT s.branch_code FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s AND s.is_active
    """, (chain_code,))
    return {(r[0] or "").lstrip("0") or "0" for r in rows}

def db_store_id(chain_code, norm_branch_code):
    """Look up store_id using LTRIM to handle leading-zero variations."""
    rows = db_query("""
        SELECT s.store_id FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s
          AND (LTRIM(s.branch_code, '0') = %s OR s.branch_code = %s)
          AND s.is_active LIMIT 1
    """, (chain_code, norm_branch_code or "0", norm_branch_code))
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

    # ── EXTRA branch investigation with fixed UTF-16 parser ───────
    print("\n=== EXTRA BRANCH INVESTIGATION (UTF-16 fix) ===")
    for chain_code in ["YOCHANANOF", "OSHAR_AD"]:
        username = PP_ACCOUNTS[chain_code]
        print(f"\n[{chain_code}] Logging in ...")
        sess = pp_login(username)
        files = pp_list_files(sess)

        feed_price_codes = store_codes_from_price_files(files)
        db_codes = db_active_branch_codes(chain_code)
        extra = db_codes - feed_price_codes

        stores_files = sorted([f for f in files if re.match(r"^Stores", f, re.I)], reverse=True)
        feed_store_xml_codes = set()
        feed_store_names = {}
        if stores_files:
            raw = pp_download(sess, stores_files[0])
            print(f"  StoresFull: {stores_files[0]}, raw={len(raw)}b, starts={raw[:4].hex()}")
            feed_stores = parse_storesfull(raw)
            feed_store_xml_codes = {s[0] for s in feed_stores}
            feed_store_names = {s[0]: f"{s[2]} / {s[3]}" for s in feed_stores}
            print(f"  StoresFull XML: {len(feed_stores)} stores, codes={sorted(feed_store_xml_codes)}")

        print(f"  Feed price-file codes ({len(feed_price_codes)}): {sorted(feed_price_codes)}")
        print(f"  DB active codes ({len(db_codes)}): {sorted(db_codes)}")
        print(f"  EXTRA (in DB but no price file) ({len(extra)}): {sorted(extra)}")

        for code in sorted(extra):
            in_storesfull = code in feed_store_xml_codes
            store_info = feed_store_names.get(code, "—")
            is_demo = "-ASH-0" in code or "(דמו)" in code
            print(f"    {code}: in_storesfull={in_storesfull}, feed_name={store_info}, demo={is_demo}")
            if not in_storesfull:
                action = "mark_inactive"
                reason = "DEMO_ENTRY" if is_demo else "NOT_IN_CURRENT_STORESFULL"
            else:
                action = "leave_active_no_prices"
                reason = "IN_STORESFULL_NO_PRICE_FILE"
            findings["EXTRA"].append({
                "chain": chain_code, "branch_code": code,
                "in_storesfull": in_storesfull, "reason": reason, "action": action
            })

    # ── CORRECTNESS SAMPLING with fixed parser + lookup ───────────
    print("\n=== CORRECTNESS SAMPLING (fixed parsers + LTRIM lookup) ===")
    for chain_code, username in PP_ACCOUNTS.items():
        print(f"\n[{chain_code}] ...")
        sess = pp_login(username)
        files = pp_list_files(sess)
        feed_codes = store_codes_from_price_files(files)
        db_codes = db_active_branch_codes(chain_code)
        common = feed_codes & db_codes
        print(f"  feed={len(feed_codes)} db={len(db_codes)} common={len(common)}")

        if not common:
            print("  No common stores — skipping")
            continue

        price_files_sorted = sorted([f for f in files if re.match(r"^PriceFull", f, re.I)], reverse=True)
        total_sampled = 0; total_missing = 0; total_mismatch = 0; mismatch_examples = []

        # Sample 3 stores: first, middle, last in sorted list
        sorted_common = sorted(common)
        n = len(sorted_common)
        indices = sorted({0, n // 2, n - 1})
        selected = [sorted_common[i] for i in indices]

        for sample_store in selected:
            rx_store = re.compile(rf"^PriceFull\d+-\d+-0*{re.escape(sample_store)}-\d+-\d+\.", re.I)
            store_files = [f for f in price_files_sorted if rx_store.match(f)]
            if not store_files:
                print(f"  store_code={sample_store}: no price file found in feed listing")
                continue
            store_file = store_files[0]
            store_id = db_store_id(chain_code, sample_store)
            if not store_id:
                print(f"  store_code={sample_store}: STILL no store_id found in DB (norm={sample_store!r})")
                continue

            print(f"  Sampling store_code={sample_store} store_id={store_id} file={store_file}")
            raw = pp_download(sess, store_file)
            print(f"    raw={len(raw)}b starts={raw[:4].hex()}")
            feed_items = parse_pricefull(raw, max_rows=3000)
            print(f"    parsed={len(feed_items)} items")

            if not feed_items:
                # Debug: show first 500 bytes after encoding conversion
                stream = bytes_to_xml_stream(raw)
                head = stream.read(500)
                print(f"    DEBUG stream head: {head!r}")
                findings["UNRESOLVED"].append({
                    "chain": chain_code, "store": sample_store,
                    "issue": f"parse_pricefull returned 0 items from {store_file} ({len(raw)}b)"
                })
                continue

            db_prices = db_prices_for_store(store_id)
            n_sample = max(int(len(feed_items) * 0.05), min(200, len(feed_items)))
            sample = random.sample(feed_items, min(n_sample, len(feed_items)))
            total_sampled += len(sample)

            miss = sum(1 for bc, _, _ in sample if bc not in db_prices)
            mism = [(bc, nm, fp, db_prices[bc]) for bc, nm, fp in sample
                    if bc in db_prices and abs(db_prices[bc] - fp) > Decimal("0.01")]
            total_missing += miss
            total_mismatch += len(mism)
            mismatch_examples.extend(mism[:3])
            print(f"    sample={len(sample)} missing_in_db={miss} price_mismatch={len(mism)}")
            if mism:
                for bc, nm, fp, dp in mism[:2]:
                    print(f"      barcode={bc} feed={fp} db={dp} ({nm[:30]})")

        correctness_results[chain_code] = {
            "total_sampled": total_sampled,
            "missing_in_db": total_missing,
            "price_mismatches": total_mismatch,
            "mismatch_examples": [{"barcode": b, "name": n, "feed": str(f), "db": str(d)}
                                   for b, n, f, d in mismatch_examples[:5]]
        }
        if total_mismatch > 0:
            findings["MISMATCHED"].append({
                "chain": chain_code, "count": total_mismatch,
                "examples": correctness_results[chain_code]["mismatch_examples"]
            })
        if total_missing > 0 and total_sampled > 0:
            pct = 100 * total_missing / total_sampled
            if pct > 5:
                findings["MISSING"].append({
                    "chain": chain_code, "category": "products_in_sample",
                    "count": total_missing, "pct": round(pct, 1), "sampled": total_sampled
                })

    # ── Report ────────────────────────────────────────────────────
    print("\n" + "=" * 60)
    print("ITERATION 3 — REPORT")
    print("=" * 60)
    for cat, items in findings.items():
        print(f"\n{cat} ({len(items)}):")
        for f in items:
            print(f"  {f}")

    print("\nCORRECTNESS:")
    for chain, r in correctness_results.items():
        pct_m = 100 * r["missing_in_db"] / r["total_sampled"] if r["total_sampled"] else 0
        pct_x = 100 * r["price_mismatches"] / r["total_sampled"] if r["total_sampled"] else 0
        print(f"  {chain:<20} sampled={r['total_sampled']} miss={r['missing_in_db']} ({pct_m:.1f}%) "
              f"mismatch={r['price_mismatches']} ({pct_x:.1f}%)")

    out = "/tmp/verify_iter3.json"
    with open(out, "w") as fp:
        json.dump({"findings": findings, "correctness": correctness_results,
                   "run_at": NOW.isoformat()}, fp, ensure_ascii=False, indent=2)
    print(f"\nSaved: {out}")

if __name__ == "__main__":
    main()
