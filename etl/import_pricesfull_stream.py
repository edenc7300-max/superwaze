# ─────────────────────────────────────────────────────────────────
# import_pricesfull_stream.py — V18 (food-and-dining integration)
# ─────────────────────────────────────────────────────────────────
# שינויים מ-V17:
#   1. ItemNm (רמי לוי) + ManuName נוספו לחיפוש שדות
#   2. ManufacturerName נשמר בטבלת products
#   3. bIsWeighted נקרא מה-XML ומעדכן products.is_weighted
#   4. UnitOfMeasurePrice נשמר ב-store_prices_latest.unit_price
#   5. PriceUpdateDate נשמר ב-store_prices_latest.price_update_date
#   6. ברקוד שמתחיל ב-2 → is_private_label = TRUE
#   7. Encoding fallback: UTF-8 → Windows-1255 → ISO-8859-8
#   8. store_chains.last_etl_success_at מתעדכן בסיום
# ─────────────────────────────────────────────────────────────────

import argparse, io
from decimal import Decimal
from datetime import date, datetime
from lxml import etree
import psycopg
import os
from xml_file_utils import read_xml_container, xml_bytes_to_utf8_stream

# ── שדות XML לפי וריאציות בין רשתות (מקור: chain-feeds.md) ──
BARCODE_FIELDS = ("ItemCode", "Barcode", "barCode", "Code")
NAME_FIELDS    = ("ItemName", "Name", "itemName", "ItemNm")           # V18: ItemNm (רמי לוי)
MANU_FIELDS    = ("ManufacturerName", "ManuName", "Manufacturer")     # V18: ManuName variant
PRICE_FIELDS   = ("ItemPrice", "Price", "itemPrice")
UNIT_PRICE_FLD = ("UnitOfMeasurePrice", "UnitPrice", "unitPrice")     # V18: מחיר ליחידה
WEIGHTED_FLD   = ("bIsWeighted", "IsWeighted", "isWeighted")          # V18: מוצר שקיל
UPDATE_FLD     = ("PriceUpdateDate", "UpdateDate", "LastUpdateDate")   # V18: תאריך עדכון
UNIT_FLD       = ("UnitOfMeasure", "unitOfMeasure", "UnitOfMeasureName")  # unit column


def open_maybe_gz(path: str):
    """Open XML, gzip, or zip retailer files with encoding fallback."""
    raw = read_xml_container(path)
    return xml_bytes_to_utf8_stream(raw, ("utf-8", "windows-1255", "iso-8859-8"))
def get_db():
    url = os.getenv("SUPERWAZE_DB")
    if not url:
        raise SystemExit("Missing SUPERWAZE_DB")
    return url


def safe_decimal(s: str):
    try:
        return Decimal(s)
    except Exception:
        return None


def _text(el, *tags) -> str:
    """Extract text from first matching child element."""
    for tag in tags:
        x = el.find(tag)
        if x is not None and (x.text or "").strip():
            return x.text.strip()
    return ""


def _parse_date(s: str):
    """Parse PriceUpdateDate from common retailer XML date/datetime formats."""
    if not s:
        return None
    value = s.strip()
    if "T" in value:
        value = value.split("T", 1)[0]
    if " " in value:
        value = value.split(" ", 1)[0]
    for fmt in ("%Y-%m-%d", "%Y/%m/%d", "%Y%m%d", "%d/%m/%Y", "%d-%m-%Y", "%d.%m.%Y"):
        try:
            return datetime.strptime(value, fmt).date()
        except ValueError:
            continue
    return None


def iter_items(f):
    """
    Stream-parse XML/GZ, yielding normalized tuples per product.
    Yields: (barcode, name, manufacturer, price, unit_price, is_weighted, update_date)
    """
    ctx = etree.iterparse(f, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag = (el.tag.lower() if isinstance(el.tag, str) else "")
        if not (tag.endswith("product") or tag.endswith("item")):
            continue

        barcode = _text(el, *BARCODE_FIELDS)
        if not barcode:
            el.clear()
            continue

        name         = _text(el, *NAME_FIELDS)
        manufacturer = _text(el, *MANU_FIELDS) or None
        price        = safe_decimal(_text(el, *PRICE_FIELDS))
        unit_price   = safe_decimal(_text(el, *UNIT_PRICE_FLD)) or None
        is_weighted    = _text(el, *WEIGHTED_FLD) == "1"
        update_date    = _parse_date(_text(el, *UPDATE_FLD))
        unit_of_measure = _text(el, *UNIT_FLD) or "יח'"

        if price is None:
            el.clear()
            continue

        yield (barcode, name, manufacturer, price, unit_price, is_weighted, update_date, unit_of_measure)

        el.clear()
        while el.getprevious() is not None:
            del el.getparent()[0]


def flush(conn, store_id, run_id, old, rows):
    """
    Batch upsert products + prices.
    rows: list of (barcode, name, manufacturer, price, unit_price, is_weighted, update_date)
    """
    cur = conn.cursor()

    # ── Products: upsert with manufacturer + is_weighted + is_private_label ──
    product_data = []
    for (bc, name, manu, _, _, weighted, _, unit_om) in rows:
        is_private = bc.startswith("2")   # V18: ברקוד פנימי (chain-feeds.md שורה 114)
        product_data.append((bc, name, manu, weighted, is_private, unit_om))

    cur.executemany(
        """INSERT INTO products(barcode, product_name, manufacturer, is_weighted, is_private_label, unit, avg_pick_sec)
             VALUES (%s, %s, %s, %s, %s, %s, 30)
             ON CONFLICT (barcode) DO UPDATE SET
                product_name     = EXCLUDED.product_name,
                manufacturer     = COALESCE(EXCLUDED.manufacturer, products.manufacturer),
                is_weighted      = EXCLUDED.is_weighted,
                is_private_label = EXCLUDED.is_private_label,
                unit             = COALESCE(EXCLUDED.unit, products.unit)""",
        product_data
    )

    barcodes = [bc for (bc, *_) in rows]
    cur.execute("SELECT barcode, product_id FROM products WHERE barcode = ANY(%s)", (barcodes,))
    pid = {b: p for (b, p) in cur.fetchall()}

    # ── Prices: upsert with unit_price + price_update_date ──
    up = []; ch = []; snap = []
    for (bc, _, _, price, unit_price, _, update_date, *_) in rows:
        product_id = pid.get(bc)
        if not product_id:
            continue

        up.append((store_id, product_id, price, unit_price, update_date))

        op = old.get(bc)
        if op is None or op != price:
            ch.append((store_id, product_id, op, price, run_id))
            snap.append((date.today(), store_id, product_id, price))
            old[bc] = price

    cur.executemany(
        """INSERT INTO store_prices_latest(store_id, product_id, price, unit_price, price_update_date, updated_at)
             VALUES (%s, %s, %s, %s, %s, NOW())
             ON CONFLICT (store_id, product_id) DO UPDATE SET
                price             = EXCLUDED.price,
                unit_price        = COALESCE(EXCLUDED.unit_price, store_prices_latest.unit_price),
                price_update_date = COALESCE(EXCLUDED.price_update_date, store_prices_latest.price_update_date),
                updated_at        = NOW()""",
        up
    )

    # store_price_changes and store_prices_daily not in live schema
    if ch:
        pass

    conn.commit()
    return len(rows), len(ch)


def update_chain_etl_status(conn, store_id, total_items):
    """V18: Update store_chains.last_etl_success_at for stale data detection."""
    cur = conn.cursor()
    cur.execute("""
        UPDATE store_chains SET
            last_etl_success_at = NOW(),
            last_etl_item_count = %s
        WHERE chain_id = (SELECT chain_id FROM stores WHERE store_id = %s)
    """, (total_items, store_id))
    conn.commit()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--store_id", type=int, required=True)
    ap.add_argument("--file", required=True)
    ap.add_argument("--run_id", required=True)
    ap.add_argument("--batch", type=int, default=5000)
    args = ap.parse_args()

    with open_maybe_gz(args.file) as f, psycopg.connect(get_db()) as conn:
        cur = conn.cursor()
        cur.execute("""
            SELECT p.barcode, l.price
            FROM store_prices_latest l JOIN products p ON p.product_id=l.product_id
            WHERE l.store_id=%s
        """, (args.store_id,))
        old = {b: Decimal(str(pr)) for (b, pr) in cur.fetchall()}

        buffer = []; total = 0; changed = 0
        for item in iter_items(f):
            buffer.append(item)
            if len(buffer) >= args.batch:
                t, c = flush(conn, args.store_id, args.run_id, old, buffer)
                total += t; changed += c
                buffer = []
        if buffer:
            t, c = flush(conn, args.store_id, args.run_id, old, buffer)
            total += t; changed += c

        # V18: Update chain ETL status for stale detection
        update_chain_etl_status(conn, args.store_id, total)

        print(f"✅ Imported total={total} changed={changed} store_id={args.store_id}")


if __name__ == "__main__":
    main()
