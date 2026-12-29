"""
docker_verify5.py — Iteration 5
Verify FRESHMARKET, KESHEET_TEAMIM, DOR_ALON after their ETL imports.
Also re-check staleness for all supported/partial chains.
Uses the fixed parsers from docker_verify4.py.
"""
import json, re, random, gzip, io
from datetime import datetime, timezone
from decimal import Decimal
import psycopg, requests, urllib3
urllib3.disable_warnings()
from lxml import etree

DB = "host=postgres port=5432 dbname=superwaze user=postgres password=postgres"
PP_BASE = "https://url.publishedprices.co.il"
UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"
NOW = datetime.now(timezone.utc)
STALE_HOURS = 26

PP_ACCOUNTS = {
    "FRESHMARKET":    "freshmarket",
    "KESHEET_TEAMIM": "Keshet",
    "DOR_ALON":       "doralon",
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
    tok = re.search(r'name="csrftoken" content="([^"]+)"', r.text)
    if not tok:
        raise RuntimeError(f"No CSRF token for {username}")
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
    r = s.get(PP_BASE + "/file/d/" + name, timeout=120)
    r.raise_for_status()
    raw = r.content
    if raw[:2] == b'\x1f\x8b':
        raw = gzip.decompress(raw)
    return raw

def bytes_to_xml_stream(raw):
    if raw[:2] == b'\xff\xfe':
        text = raw.decode("utf-16-le", errors="replace").lstrip('﻿')
        return io.BytesIO(text.encode("utf-8"))
    if raw[:2] == b'\xfe\xff':
        text = raw.decode("utf-16-be", errors="replace").lstrip('﻿')
        return io.BytesIO(text.encode("utf-8"))
    if raw[:3] == b'\xef\xbb\xbf':
        raw = raw[3:]
    for enc in ("utf-8", "windows-1255", "iso-8859-8"):
        try:
            text = raw.decode(enc)
            if text.startswith("<?xml"):
                text = text[text.index("?>") + 2:]
            return io.BytesIO(text.encode("utf-8"))
        except (UnicodeDecodeError, ValueError):
            continue
    return io.BytesIO(raw)

def parse_pricefull(raw_bytes, max_rows=5000):
    data = bytes_to_xml_stream(raw_bytes)
    items = []
    ctx = etree.iterparse(data, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag = (el.tag.lower() if isinstance(el.tag, str) else "")
        if not (tag.endswith("product") or tag.endswith("item")):
            continue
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
        if not barcode or not price_s:
            el.clear()
            while el.getprevious() is not None:
                del el.getparent()[0]
            continue
        try:
            items.append((barcode, name, Decimal(price_s)))
        except Exception:
            pass
        el.clear()
        while el.getprevious() is not None:
            del el.getparent()[0]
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
            continue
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

def store_codes_from_price_files(files):
    rx = re.compile(r"^PriceFull\d+-\d+-(\d+)-\d+-\d+\.", re.I)
    codes = set()
    for f in files:
        m = rx.match(f)
        if m:
            codes.add(m.group(1).lstrip("0") or "0")
    return codes

def db_active_codes(chain_code):
    rows = db_query("""
        SELECT s.branch_code FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s AND s.is_active
    """, (chain_code,))
    return {(r[0] or "").lstrip("0") or "0" for r in rows}

def db_store_id(chain_code, norm_code):
    rows = db_query("""
        SELECT s.store_id FROM stores s
        JOIN store_chains c ON c.chain_id = s.chain_id
        WHERE c.chain_code = %s
          AND (LTRIM(s.branch_code, '0') = %s OR s.branch_code = %s)
          AND s.is_active LIMIT 1
    """, (chain_code, norm_code or "0", norm_code))
    return rows[0][0] if rows else None

def db_prices_for_store(store_id):
    rows = db_query("""
        SELECT p.barcode, spl.price
        FROM store_prices_latest spl JOIN products p ON p.product_id = spl.product_id
        WHERE spl.store_id = %s
    """, (store_id,))
    return {r[0]: Decimal(str(r[1])) for r in rows}

def check_chain(chain_code, username, findings, correctness_results, sample_n=3):
    print(f"\n[{chain_code}] ...")
    try:
        sess = pp_login(username)
    except Exception as e:
        print(f"  LOGIN FAILED: {e}")
        findings["UNRESOLVED"].append({"chain": chain_code, "issue": f"login: {e}"})
        return

    files = pp_list_files(sess)
    feed_codes = store_codes_from_price_files(files)
    db_codes = db_active_codes(chain_code)
    missing = feed_codes - db_codes
    extra = db_codes - feed_codes

    print(f"  feed={len(feed_codes)} db={len(db_codes)} missing={len(missing)} extra={len(extra)}")

    # StoresFull to distinguish extra (active/closed vs demo)
    stores_files = sorted([f for f in files if re.match(r"^Stores", f, re.I)], reverse=True)
    feed_xml_codes = set()
    if stores_files:
        raw = pp_download(sess, stores_files[0])
        feed_stores = parse_storesfull(raw)
        feed_xml_codes = {s[0] for s in feed_stores}
        print(f"  StoresFull: {stores_files[0]} → {len(feed_stores)} stores")

    for code in sorted(missing):
        print(f"  MISSING branch={code}")
        findings["MISSING"].append({"chain": chain_code, "branch_code": code,
                                     "category": "branch_has_price_file_not_in_db"})

    for code in sorted(extra):
        in_xml = code in feed_xml_codes
        is_demo = not code.replace(".", "").isdigit()
        reason = "ACTIVE_STORE_NO_PRICE_FILE" if in_xml else ("DEMO_ENTRY" if is_demo else "CLOSED_NOT_IN_FEED")
        action = "leave_active_monitor" if in_xml else "mark_inactive"
        print(f"  EXTRA branch={code} in_storesfull={in_xml} reason={reason}")
        findings["EXTRA"].append({"chain": chain_code, "branch_code": code,
                                   "in_storesfull": in_xml, "reason": reason, "action": action})

    # Correctness sampling: pick up to sample_n stores from common set
    common = sorted(feed_codes & db_codes)
    n = len(common)
    if n == 0:
        print("  No common stores — skipping correctness")
        return

    if n <= sample_n:
        selected = common
    else:
        idxs = sorted({0, n // 2, n - 1})
        selected = [common[i] for i in idxs]

    price_files_sorted = sorted([f for f in files if re.match(r"^PriceFull", f, re.I)], reverse=True)
    total_s = 0; total_miss = 0; total_mism = 0; mism_ex = []

    for sc in selected:
        rx = re.compile(rf"^PriceFull\d+-\d+-0*{re.escape(sc)}-\d+-\d+\.", re.I)
        sf = [f for f in price_files_sorted if rx.match(f)]
        if not sf:
            print(f"  store={sc}: no price file matched")
            continue
        sid = db_store_id(chain_code, sc)
        if not sid:
            print(f"  store={sc}: no store_id in DB (LTRIM lookup failed)")
            findings["UNRESOLVED"].append({"chain": chain_code, "branch_code": sc,
                                            "issue": "store_id not found in DB after LTRIM"})
            continue

        print(f"  Sampling store={sc} id={sid} file={sf[0]}")
        raw = pp_download(sess, sf[0])
        feed_items = parse_pricefull(raw, max_rows=5000)
        print(f"    feed={len(feed_items)} items")

        if not feed_items:
            findings["UNRESOLVED"].append({"chain": chain_code, "branch_code": sc,
                                            "issue": f"parse_pricefull returned 0 from {sf[0]}"})
            continue

        db_p = db_prices_for_store(sid)
        db_count = len(db_p)
        ns = max(int(len(feed_items) * 0.05), min(200, len(feed_items)))
        sample = random.sample(feed_items, min(ns, len(feed_items)))
        total_s += len(sample)

        miss = sum(1 for bc, _, _ in sample if bc not in db_p)
        mism = [(bc, nm, fp, db_p[bc]) for bc, nm, fp in sample
                if bc in db_p and abs(db_p[bc] - fp) > Decimal("0.01")]
        total_miss += miss; total_mism += len(mism); mism_ex.extend(mism[:3])
        print(f"    db_prices={db_count} sample={len(sample)} miss={miss} mismatch={len(mism)}")
        if db_count == 0:
            findings["MISSING"].append({"chain": chain_code, "branch_code": sc,
                                         "category": "store_has_no_prices_in_db",
                                         "feed_items": len(feed_items)})
        if mism:
            for bc, nm, fp, dp in mism[:2]:
                print(f"      {bc}: feed={fp} db={dp} ({nm[:30]})")

    correctness_results[chain_code] = {
        "total_sampled": total_s,
        "missing_in_db": total_miss,
        "price_mismatches": total_mism,
        "mismatch_examples": [{"barcode": b, "name": n, "feed": str(f), "db": str(d)}
                               for b, n, f, d in mism_ex[:5]]
    }
    miss_pct = 100 * total_miss / total_s if total_s else 0
    mism_pct = 100 * total_mism / total_s if total_s else 0
    print(f"  TOTAL sampled={total_s} miss={total_miss} ({miss_pct:.1f}%) mismatch={total_mism} ({mism_pct:.1f}%)")

    if total_mism > 0:
        findings["MISMATCHED"].append({"chain": chain_code, "count": total_mism,
                                        "examples": correctness_results[chain_code]["mismatch_examples"]})
    if total_s > 0 and miss_pct > 5:
        findings["MISSING"].append({"chain": chain_code, "category": "products_in_sample_missing_from_db",
                                     "count": total_miss, "pct": round(miss_pct, 1), "sampled": total_s})

def main():
    findings = {"MISSING": [], "EXTRA": [], "MISMATCHED": [], "STALE": [], "UNRESOLVED": []}
    correctness_results = {}

    # ── Staleness check ───────────────────────────────────────
    print("\n=== STALENESS CHECK ===")
    etl_rows = db_query("""
        SELECT chain_code, last_etl_success_at, status
        FROM store_chains
        WHERE status IN ('supported', 'partial')
        ORDER BY chain_code
    """)
    for chain_code, last_at, status in etl_rows:
        if last_at is None:
            label = "STALE" if status == "supported" else "partial-never-run"
            print(f"  {label:<6} {chain_code}: never imported (status={status})")
            if status == "supported":
                findings["STALE"].append({"chain": chain_code, "reason": "never imported"})
            continue
        age = (NOW - last_at).total_seconds() / 3600
        if age > STALE_HOURS:
            print(f"  STALE  {chain_code}: {age:.1f}h old")
            findings["STALE"].append({"chain": chain_code, "reason": f"{age:.1f}h since last ETL",
                                       "last_etl": str(last_at), "age_hours": round(age, 1)})
        else:
            print(f"  ok     {chain_code}: {age:.1f}h old")

    # ── Per-chain verification ────────────────────────────────
    print("\n=== CHAIN VERIFICATION ===")
    for chain_code, username in PP_ACCOUNTS.items():
        check_chain(chain_code, username, findings, correctness_results)

    # ── Report ────────────────────────────────────────────────
    print("\n" + "=" * 60)
    print("ITERATION 5 — REPORT")
    print("=" * 60)
    for cat, items in findings.items():
        print(f"\n{cat} ({len(items)}):")
        for f in items:
            print(f"  {f}")

    print("\nCORRECTNESS (sampled chains):")
    for ch, r in correctness_results.items():
        ts = r["total_sampled"]
        pm = 100 * r["missing_in_db"] / ts if ts else 0
        px = 100 * r["price_mismatches"] / ts if ts else 0
        print(f"  {ch:<22} sampled={ts:>5} miss={r['missing_in_db']:>4} ({pm:.1f}%) "
              f"mismatch={r['price_mismatches']:>4} ({px:.1f}%)")

    total_findings = sum(len(v) for v in findings.values())
    print(f"\nTotal findings: {total_findings}")

    out = "/tmp/verify_iter5.json"
    with open(out, "w") as fp:
        json.dump({"findings": findings, "correctness": correctness_results,
                   "run_at": NOW.isoformat()}, fp, ensure_ascii=False, indent=2)
    print(f"Saved: {out}")

if __name__ == "__main__":
    main()
