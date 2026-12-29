# הסבר בעברית:
# ETL ל-StoresFull (XML או GZ) – זרימתי, בלי להעמיס זיכרון.
# ממלא/מעדכן טבלת stores (רשתות + סניפים בכל הערים).
#
# שימוש:
#   python import_storesfull_stream.py --chain_code RAMI_LEVY --file StoresFull.xml.gz --source cerberus
#
# מה נדרש ממך פיזית:
# - לדעת chain_code אצלנו (store_chains.chain_code)
# - להביא קובץ StoresFull אמיתי של הרשת
#
import argparse, os, re, sys
from pathlib import Path
from lxml import etree
import psycopg

sys.path.insert(0, str(Path(__file__).parent))
from cbs_city_codes import normalize_city as _cbs_normalize
from xml_file_utils import read_xml_container, xml_bytes_to_utf8_stream

def open_maybe_gz(path:str):
    """Open XML, gzip, or zip retailer files with encoding fallback."""
    raw = read_xml_container(path)
    return xml_bytes_to_utf8_stream(raw, ("utf-8", "windows-1255", "iso-8859-8"))
def db_url():
    url=os.getenv("SUPERWAZE_DB")
    if not url:
        raise SystemExit("Missing SUPERWAZE_DB")
    return url

def safe_float(x):
    try: return float(x)
    except: return None

def normalize_city(s:str)->str:
    s=(s or "").strip()
    s = _cbs_normalize(s)           # convert CBS numeric codes → Hebrew names
    return re.sub(r"\s+"," ",s)

def normalize_address(s:str)->str:
    s=(s or "").strip()
    return re.sub(r"\s+"," ",s)

def child_text(el, *names) -> str:
    wanted = {name.lower() for name in names}
    for child in el:
        tag = child.tag
        if not isinstance(tag, str):
            continue
        local = tag.rsplit("}", 1)[-1].lower()
        if local in wanted and (child.text or "").strip():
            return child.text.strip()
    return ""

def iter_stores(fileobj):
    # expected fields vary by retailer/provider. We'll try multiple tags.
    ctx=etree.iterparse(fileobj, events=("end",), recover=True, huge_tree=True)
    for _, el in ctx:
        tag=(el.tag.lower() if isinstance(el.tag,str) else "")
        if tag.endswith("store") or tag.endswith("branch"):
            code=child_text(el, "StoreId", "StoreCode", "StoreNumber", "BranchCode", "StoreID", "StoreNo", "StoreNum", "BranchId", "BranchID", "BranchNo", "BranchNum", "SubChainStoreId")
            name=child_text(el, "StoreName", "BranchName", "Name", "StoreNm", "BranchNm")
            city=child_text(el, "City", "CityName", "StoreCity", "CityNm")
            address=child_text(el, "Address", "Street", "StoreAddress", "StreetName", "StoreStreet", "BranchAddress")
            lat=safe_float(child_text(el, "Latitude", "Lat", "StoreLatitude", "X"))
            lng=safe_float(child_text(el, "Longitude", "Lng", "Lon", "Long", "StoreLongitude", "Y"))

            # some feeds use ITM grid instead of WGS84 – not handled here automatically.
            # If you detect ITM, convert before insert (future improvement).
            if not code or not name:
                el.clear(); continue

            yield (code, name, normalize_city(city), normalize_address(address), lat, lng)

            el.clear()
            while el.getprevious() is not None:
                del el.getparent()[0]

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument("--chain_code", required=True)
    ap.add_argument("--file", required=True)
    ap.add_argument("--source", default="transparency")
    ap.add_argument("--batch", type=int, default=2000)
    args=ap.parse_args()

    with psycopg.connect(db_url()) as conn, open_maybe_gz(args.file) as f:
        cur=conn.cursor()
        cur.execute("SELECT chain_id FROM store_chains WHERE chain_code=%s", (args.chain_code,))
        row=cur.fetchone()
        if not row:
            raise SystemExit(f"Unknown chain_code {args.chain_code}")
        chain_id=row[0]

        buffer=[]
        total=0
        for code,name,city,address,lat,lng in iter_stores(f):
            buffer.append((chain_id, name, city or '', address or None, code, lat, lng))
            if len(buffer)>=args.batch:
                total += flush(conn, buffer)
                buffer=[]
        if buffer:
            total += flush(conn, buffer)

        print(f"✅ StoresFull imported: chain_code={args.chain_code} rows={total}")
        if total == 0:
            raise SystemExit(f"StoresFull parsed 0 rows for {args.chain_code}; check XML field names/schema")

def flush(conn, rows):
    cur=conn.cursor()
    cur.executemany(
        """INSERT INTO stores(chain_id, branch_name, city, address, branch_code, latitude, longitude, is_active)
             VALUES (%s,%s,%s,%s,%s,%s,%s,TRUE)
             ON CONFLICT (chain_id, branch_code) DO UPDATE SET
                branch_name=EXCLUDED.branch_name,
                city=EXCLUDED.city,
                address=EXCLUDED.address,
                latitude=COALESCE(EXCLUDED.latitude, stores.latitude),
                longitude=COALESCE(EXCLUDED.longitude, stores.longitude),
                is_active=TRUE""",
        rows
    )
    conn.commit()
    return len(rows)

if __name__=="__main__":
    main()
