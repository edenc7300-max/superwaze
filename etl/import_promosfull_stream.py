# SuperWaze — ETL PromosFull
# מייבא קבצי מבצעים (XML/GZ) מ-API שקיפות ישראל.
# מנרמל שדות מובנים (min_qty, discounted_price וכו') + שומר raw_json.
#
# שימוש:
#   python import_promosfull_stream.py --store_id 1 --file PromosFull.xml.gz

import argparse, os, re
from datetime import date
from lxml import etree
import psycopg
from xml_file_utils import read_xml_container, xml_bytes_to_utf8_stream

# ── מיפוי שמות שדות XML → שמות קנוניים ────────────────────────
# הרשתות השונות משתמשות בשמות שדות שונים — ממפה לקנוני אחד.

# שדה ברקוד
BARCODE_FIELDS = ["ItemCode", "Barcode", "barCode", "MktBarcode", "ManufacturerItemDescription"]

# סוג מבצע
PROMO_TYPE_FIELDS = ["PromoType", "DiscountType", "RewardType"]

# תיאור
DESC_FIELDS = ["Description", "PromoDescription", "ItemName", "PromotionName", "PromotionDescription"]

# תאריכים — including Shufersal DateTime format
START_DATE_FIELDS = ["StartDate", "PromotionStartDate", "FromDate", "PromotionStartDateTime"]
END_DATE_FIELDS   = ["EndDate",   "PromotionEndDate",   "ToDate",   "PromotionEndDateTime"]

# מחיר מבצע קבוע
DISCOUNTED_PRICE_FIELDS = ["DiscountedPrice", "SalePrice", "ClubPrice", "DiscountPrice", "MinNoOfItemOfered"]

# אחוז הנחה
DISCOUNT_PCT_FIELDS = ["DiscountPercent", "DiscountRate", "PercentDiscount"]

# כמות מינימום
MIN_QTY_FIELDS = ["MinQty", "MinNoOfItems", "RequiredQty", "BuyQty"]

# כמות מקסימום
MAX_QTY_FIELDS = ["MaxQty", "MaxItems"]

# פריטים חינם
REWARD_QTY_FIELDS = ["GiftQty", "FreeQty", "GetQty", "RewardQty"]

# מועדון
MEMBER_ONLY_FIELDS = ["ClubPromo", "IsClubMember", "MembersOnly"]
CLUB_ID_FIELDS = ["ClubId", "ClubID"]

# This parser change is intentionally non-retroactive. Existing promotion rows
# are corrected only through a reviewed, controlled PromoFull re-import.


def open_maybe_gz(path: str):
    """Open XML, gzip, or zip retailer files with encoding fallback."""
    raw = read_xml_container(path)
    return xml_bytes_to_utf8_stream(raw, ("utf-8", "windows-1255", "iso-8859-8"))
def db_url():
    url = os.getenv("SUPERWAZE_DB")
    if not url:
        raise SystemExit("Missing env var: SUPERWAZE_DB")
    return url


def text(el, *names) -> str:
    """שלוף ערך טקסט מהאלמנט לפי רשימת שמות אפשריים."""
    for name in names:
        x = el.find(name)
        if x is not None and x.text:
            return x.text.strip()
    return ""


def parse_date(s: str) -> date | None:
    """פרס תאריך בפורמטים: YYYY-MM-DD, YYYYMMDD, DD/MM/YYYY, ISO datetime with T."""
    s = (s or "").strip()
    if not s or s == "0" or s == "00000000":
        return None
    # Strip time part: "2026-06-15T00:00:00.000" → "2026-06-15"
    if "T" in s:
        s = s.split("T")[0]
    if len(s) == 8 and s.isdigit():
        try:
            return date(int(s[:4]), int(s[4:6]), int(s[6:8]))
        except Exception:
            pass
    m = re.match(r"(\d{4})[-/](\d{1,2})[-/](\d{1,2})", s)
    if m:
        try:
            return date(int(m.group(1)), int(m.group(2)), int(m.group(3)))
        except Exception:
            pass
    m2 = re.match(r"(\d{1,2})[-/](\d{1,2})[-/](\d{4})", s)
    if m2:
        try:
            return date(int(m2.group(3)), int(m2.group(2)), int(m2.group(1)))
        except Exception:
            pass
    return None


def parse_promo_type(raw_type: str, el) -> str:
    """נרמל סוג מבצע לאחד מ: PRICE_CUT / MULTI_BUY / BUY_GET / PCT_OFF / OTHER."""
    t = (raw_type or "").upper()

    # זיהוי לפי ערכי שדה
    if any(x in t for x in ["CUT", "SALE", "FIXED", "PRICE"]):
        return "PRICE_CUT"
    if any(x in t for x in ["PERCENT", "PCT", "DISCOUNT"]):
        return "PCT_OFF"
    if any(x in t for x in ["GIFT", "FREE", "GET", "BUY_GET", "BUYGET"]):
        return "BUY_GET"
    if any(x in t for x in ["MULTI", "BUNDLE", "PACK"]):
        return "MULTI_BUY"

    # זיהוי לפי שדות קיימים באלמנט
    if text(el, *REWARD_QTY_FIELDS):
        return "BUY_GET"
    if text(el, *DISCOUNT_PCT_FIELDS):
        return "PCT_OFF"
    if text(el, *DISCOUNTED_PRICE_FIELDS):
        return "PRICE_CUT"
    if text(el, *MIN_QTY_FIELDS) and text(el, *DISCOUNTED_PRICE_FIELDS):
        return "MULTI_BUY"

    return "OTHER"


def to_decimal(s: str) -> float | None:
    """המר מחרוזת למספר עשרוני, None אם לא תקין."""
    try:
        v = float(s.replace(",", ".").strip())
        return v if v > 0 else None
    except Exception:
        return None


def valid_discount_pct(value: float | None) -> float | None:
    """Keep only real percent discounts. Bad feed values must not abort import."""
    if value is None:
        return None
    return value if 0 < value <= 100 else None


def valid_discounted_price(value: float | None) -> float | None:
    """Stay inside NUMERIC(10,2) and ignore impossible retail prices."""
    if value is None:
        return None
    return value if 0 < value < 100_000_000 else None


def to_int(s: str) -> int | None:
    try:
        v = int(s.strip())
        return v if v > 0 else None
    except Exception:
        return None


def is_member_only(el) -> bool:
    v = text(el, *MEMBER_ONLY_FIELDS).lower()
    if v in ("1", "true", "yes", "כן", "מועדון"):
        return True

    # Government PromoFull semantics: ClubId=0/empty means public;
    # any non-zero identifier is restricted to club members. Unknown
    # non-empty identifiers are treated as member-only (fail closed) so a
    # restricted promotion is never exposed as a public discount.
    club_id = text(el, *CLUB_ID_FIELDS).strip()
    if not club_id:
        return False
    if re.fullmatch(r"[+-]?\d+", club_id):
        return int(club_id) != 0
    return club_id.lower() not in ("none", "null", "false", "no")


def detect_stacking_mode(el, promo_type: str, member_only: bool) -> str:
    """
    קובע stacking_mode:
      ADDITIVE  — מבצע שמצטרף למבצעים אחרים (מועדון, אחוז קטן).
      EXCLUSIVE — מבצע בלעדי (ברירת מחדל).

    כללים:
    1. כל מבצע מועדון (is_member_only) → ADDITIVE
    2. PCT_OFF ≤ 10% → ADDITIVE (הנחות קטנות בדרך כלל ניתנות לשילוב)
    3. שדות XML מפורשים → ADDITIVE אם מכילים "stack"/"additive"/"club"/"accumulate"
    4. כל השאר → EXCLUSIVE
    """
    if member_only:
        return "ADDITIVE"

    # בדוק שדות XML מפורשים
    stacking_fields = ["StackingType", "PromoStackMode", "AllowStacking", "PromoAccumulate"]
    raw_val = text(el, *stacking_fields).lower()
    if any(kw in raw_val for kw in ["stack", "additive", "accumulate", "add"]):
        return "ADDITIVE"
    if any(kw in raw_val for kw in ["exclusive", "excl", "single", "alone"]):
        return "EXCLUSIVE"

    # PCT_OFF קטן — בדרך כלל ADDITIVE
    if promo_type == "PCT_OFF":
        pct_str = text(el, *DISCOUNT_PCT_FIELDS)
        pct_val = to_decimal(pct_str)
        if pct_val is not None and pct_val <= 10:
            return "ADDITIVE"

    return "EXCLUSIVE"


def iter_promos(f):
    """מנתח XML בזרימה ומחלץ מבצעים.

    תומך בשני פורמטים:
    1. ישן — ברקוד ברמת <Promotion> ישירות.
    2. שופרסל — ברקוד ב-<PromotionItem> בתוך <Groups>/<Group>/<PromotionItems>.
    """
    ctx = etree.iterparse(f, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag = (el.tag.lower() if isinstance(el.tag, str) else "")
        # Match Promotion/Promo/Deal/Sale but NOT PromotionItem
        if not (
            (tag.endswith("promotion") and not tag.endswith("promotionitem"))
            or tag.endswith("promo")
            or tag.endswith("deal")
            or tag.endswith("sale")
        ):
            continue

        desc    = text(el, *DESC_FIELDS) or None
        sd      = parse_date(text(el, *START_DATE_FIELDS))
        ed      = parse_date(text(el, *END_DATE_FIELDS))
        raw_type = text(el, *PROMO_TYPE_FIELDS)
        member_only = is_member_only(el)

        # Try nested PromotionItem first (Shufersal format)
        promo_items = el.findall(".//PromotionItem")
        if promo_items:
            for item in promo_items:
                barcode = None
                for k in BARCODE_FIELDS + ["ItemCode"]:
                    x = item.find(k)
                    if x is not None and (x.text or "").strip():
                        barcode = x.text.strip()
                        break
                if not barcode:
                    continue

                min_qty          = to_int(text(item, *MIN_QTY_FIELDS)) or 1
                max_qty          = to_int(text(item, *MAX_QTY_FIELDS))
                discounted_price = valid_discounted_price(to_decimal(text(item, *DISCOUNTED_PRICE_FIELDS)))
                discount_pct     = valid_discount_pct(to_decimal(text(item, *DISCOUNT_PCT_FIELDS)))
                reward_qty       = to_int(text(item, *REWARD_QTY_FIELDS))
                item_raw_type    = text(item, "RewardType") or raw_type
                promo_type       = parse_promo_type(item_raw_type, item)
                item_member_only = member_only or is_member_only(item)
                stacking         = detect_stacking_mode(item, promo_type, item_member_only)

                yield (
                    barcode, promo_type, desc, sd, ed,
                    min_qty, max_qty, discounted_price, discount_pct,
                    reward_qty, item_member_only, stacking
                )
        else:
            # Fallback: barcode at Promotion level (old format)
            barcode          = text(el, *BARCODE_FIELDS) or None
            promo_type       = parse_promo_type(raw_type, el)
            discounted_price = valid_discounted_price(to_decimal(text(el, *DISCOUNTED_PRICE_FIELDS)))
            discount_pct     = valid_discount_pct(to_decimal(text(el, *DISCOUNT_PCT_FIELDS)))
            min_qty          = to_int(text(el, *MIN_QTY_FIELDS)) or 1
            max_qty          = to_int(text(el, *MAX_QTY_FIELDS))
            reward_qty       = to_int(text(el, *REWARD_QTY_FIELDS))

            if not barcode and promo_type == "OTHER":
                el.clear()
                continue

            stacking = detect_stacking_mode(el, promo_type, member_only)
            yield (
                barcode, promo_type, desc, sd, ed,
                min_qty, max_qty, discounted_price, discount_pct,
                reward_qty, member_only, stacking
            )

        el.clear()
        while el.getprevious() is not None:
            del el.getparent()[0]


def flush(conn, store_id: int, rows: list) -> int:
    cur = conn.cursor()
    cur.executemany(
        """INSERT INTO promotions(
               store_id, barcode, promo_type, description,
               start_date, end_date,
               min_qty, max_qty, discounted_price, discount_pct,
               reward_qty, is_member_only, stacking_mode, is_active, updated_at)
           VALUES (%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,TRUE,NOW())
           ON CONFLICT DO NOTHING""",
        rows
    )
    # Resolve barcode → product_id for newly inserted rows
    cur.execute("""
        UPDATE promotions SET product_id = p.product_id
        FROM products p
        WHERE promotions.barcode = p.barcode
          AND promotions.product_id IS NULL
          AND promotions.store_id = %s
    """, (store_id,))
    conn.commit()
    return len(rows)


def main():
    ap = argparse.ArgumentParser(description="SuperWaze PromosFull ETL")
    ap.add_argument("--store_id", type=int, required=True)
    ap.add_argument("--file", required=True)
    ap.add_argument("--batch", type=int, default=2000)
    args = ap.parse_args()

    with psycopg.connect(db_url()) as conn, open_maybe_gz(args.file) as f:
        buf = []; total = 0; skipped = 0

        for (barcode, promo_type, desc, sd, ed,
             min_qty, max_qty, disc_price, disc_pct,
             reward_qty, member_only, stacking_mode) in iter_promos(f):

            buf.append((
                args.store_id, barcode, promo_type, desc,
                sd, ed,
                min_qty, max_qty, disc_price, disc_pct,
                reward_qty, member_only, stacking_mode,
            ))

            if len(buf) >= args.batch:
                total += flush(conn, args.store_id, buf)
                buf = []

        if buf:
            total += flush(conn, args.store_id, buf)

    print(f"✅ PromosFull imported store_id={args.store_id} rows={total} skipped={skipped}")


if __name__ == "__main__":
    main()
