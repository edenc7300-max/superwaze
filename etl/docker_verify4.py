"""
docker_verify4.py — Iteration 4
Root-cause fix: `el.clear(); continue` on non-matching elements destroys child text before
parent reads it. Production ETL correctly uses bare `continue`. Fixed in both parsers.
Also fixes StoresFull UTF-16 LE parsing (confirmed working after clear-bug fix).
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

def bytes_to_xml_stream(raw):
    """Handle UTF-16 LE/BE, UTF-8 BOM, Windows-1255."""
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

def parse_pricefull(raw_bytes, max_rows=3000):
    """
    FIX: Non-matching elements must NOT be cleared — they are children of <Item>/<Product>
    and clearing them destroys their text before the parent reads it.
    Production ETL (import_pricesfull_stream.py:101) correctly does bare `continue`.
    """
    data = bytes_to_xml_stream(raw_bytes)
    items = []
    ctx = etree.iterparse(data, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag = (el.tag.lower() if isinstance(el.tag, str) else "")
        if not (tag.endswith("product") or tag.endswith("item")):
            continue  # ← FIX: was `el.clear(); continue` which destroyed child text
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
    """Same fix: no el.clear() on non-matching elements."""
    data = bytes_to_xml_stream(raw_bytes)
    stores = []
    ctx = etree.iterparse(data, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag = (el.tag.lower() if isinstance(el.tag, str) else "")
        if not (tag.endswith("store") or tag.endswith("branch")):
            continue  # ← FIX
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

def main():
    findings = {"MISSING": [], "EXTRA": [], "MISMATCHED": [], "STALE": [], "UNRESOLVED": []}
    correctness_results = {}

    # ── Re-verify EXTRA branches with fixed parsers ────────────────
    print("\n=== EXTRA BRANCH INVESTIGATION (fixed parsers) ===")
    for chain_code in ["YOCHANANOF", "OSHAR_AD"]:
        username = PP_ACCOUNTS[chain_code]
        sess = pp_login(username)
        files = pp_list_files(sess)
        feed_price_codes = store_codes_from_price_files(files)
        db_codes = db_active_codes(chain_code)
        extra = db_codes - feed_price_codes

        stores_files = sorted([f for f in files if re.match(r"^Stores", f, re.I)], reverse=True)
        feed_xml_codes = set()
        if stores_files:
            raw = pp_download(sess, stores_files[0])
            feed_stores = parse_storesfull(raw)
            feed_xml_codes = {s[0] for s in feed_stores}
            print(f"[{chain_code}] StoresFull has {len(feed_stores)} stores: {sorted(feed_xml_codes)}")

        for code in sorted(extra):
            in_xml = code in feed_xml_codes
            is_demo = ("ASH-0" in code) or not code.replace(".", "").isdigit()
            print(f"  extra={code} in_storesfull={in_xml} demo={is_demo}")
            if not in_xml:
                findings["EXTRA"].append({
                    "chain": chain_code, "branch_code": code,
                    "in_current_storesfull": False,
                    "reason": "DEMO_ENTRY" if is_demo else "CLOSED_STORE_NOT_IN_FEED",
                    "action": "mark_inactive"
                })
            else:
                findings["EXTRA"].append({
                    "chain": chain_code, "branch_code": code,
                    "in_current_storesfull": True,
                    "reason": "ACTIVE_STORE_NO_PRICE_FILE",
                    "action": "leave_active_monitor"
                })

    # ── Correctness sampling (fixed) ────────────────────────────────
    print("\n=== CORRECTNESS SAMPLING (fixed) ===")
    for chain_code, username in PP_ACCOUNTS.items():
        print(f"\n[{chain_code}] ...")
        sess = pp_login(username)
        files = pp_list_files(sess)
        feed_codes = store_codes_from_price_files(files)
        db_codes = db_active_codes(chain_code)
        common = feed_codes & db_codes
        print(f"  feed={len(feed_codes)} db={len(db_codes)} common={len(common)}")

        price_files_sorted = sorted([f for f in files if re.match(r"^PriceFull", f, re.I)], reverse=True)
        total_s = 0; total_miss = 0; total_mism = 0; mism_ex = []

        sorted_c = sorted(common)
        n = len(sorted_c)
        sel = sorted({0, n // 2, n - 1}) if n > 0 else set()
        selected = [sorted_c[i] for i in sel]

        for sc in selected:
            rx = re.compile(rf"^PriceFull\d+-\d+-0*{re.escape(sc)}-\d+-\d+\.", re.I)
            sf = [f for f in price_files_sorted if rx.match(f)]
            if not sf:
                print(f"  store_code={sc}: no price file")
                continue
            sid = db_store_id(chain_code, sc)
            if not sid:
                print(f"  store_code={sc}: no store_id in DB")
                continue

            print(f"  Sampling store={sc} id={sid} file={sf[0]}")
            raw = pp_download(sess, sf[0])
            feed_items = parse_pricefull(raw, max_rows=5000)
            print(f"    feed items={len(feed_items)}")

            if not feed_items:
                findings["UNRESOLVED"].append({
                    "chain": chain_code, "store": sc,
                    "issue": f"parse_pricefull still returned 0 after fix — file={sf[0]}"
                })
                continue

            db_p = db_prices_for_store(sid)
            ns = max(int(len(feed_items) * 0.05), min(200, len(feed_items)))
            sample = random.sample(feed_items, min(ns, len(feed_items)))
            total_s += len(sample)

            miss = sum(1 for bc, _, _ in sample if bc not in db_p)
            mism = [(bc, nm, fp, db_p[bc]) for bc, nm, fp in sample
                    if bc in db_p and abs(db_p[bc] - fp) > Decimal("0.01")]
            total_miss += miss; total_mism += len(mism); mism_ex.extend(mism[:3])
            print(f"    sample={len(sample)} miss={miss} mismatch={len(mism)}")
            if mism:
                for bc, nm, fp, dp in mism[:2]:
                    print(f"      {bc}: feed={fp} db={dp} ({nm[:30]})")

        correctness_results[chain_code] = {
            "total_sampled": total_s, "missing_in_db": total_miss,
            "price_mismatches": total_mism,
            "mismatch_examples": [{"barcode": b, "name": n, "feed": str(f), "db": str(d)}
                                   for b, n, f, d in mism_ex[:5]]
        }
        if total_mism > 0:
            findings["MISMATCHED"].append({"chain": chain_code, "count": total_mism,
                                           "examples": correctness_results[chain_code]["mismatch_examples"]})
        if total_miss > 0 and total_s > 0 and 100 * total_miss / total_s > 5:
            findings["MISSING"].append({"chain": chain_code, "category": "products_in_sample",
                                        "count": total_miss, "pct": round(100*total_miss/total_s,1),
                                        "sampled": total_s})

    # ── Report ─────────────────────────────────────────────────────
    print("\n" + "=" * 60)
    print("ITERATION 4 — REPORT")
    print("=" * 60)
    for cat, items in findings.items():
        print(f"\n{cat} ({len(items)}):")
        for f in items:
            print(f"  {f}")

    print("\nCORRECTNESS (per supported chain):")
    for ch, r in correctness_results.items():
        pm = 100*r["missing_in_db"]/r["total_sampled"] if r["total_sampled"] else 0
        px = 100*r["price_mismatches"]/r["total_sampled"] if r["total_sampled"] else 0
        print(f"  {ch:<20} sampled={r['total_sampled']} miss={r['missing_in_db']} ({pm:.1f}%) "
              f"mismatch={r['price_mismatches']} ({px:.1f}%)")

    out = "/tmp/verify_iter4.json"
    with open(out, "w") as fp:
        json.dump({"findings": findings, "correctness": correctness_results,
                   "run_at": NOW.isoformat()}, fp, ensure_ascii=False, indent=2)
    print(f"\nSaved: {out}")

if __name__ == "__main__":
    main()
