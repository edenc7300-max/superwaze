"""
fetch_transparency_urls.py
--------------------------
מחפש את הלינקים האמיתיים לקבצי שקיפות מחירים עבור כל רשת.

בישראל, כל רשת חייבת לפרסם קבצי XML/GZ לפי חוק שקיפות המחירים 2022.
הקבצים כוללים:
  - StoresFull    — רשימת סניפים
  - PriceFull     — מחירי כל המוצרים
  - PromosFull    — מבצעים

הסקריפט הזה מגיע לדף ה-index של כל רשת ומחלץ את ה-URLs האמיתיים
כי הקבצים מתחלפים בשמות כל יום (timestamp בשם).

שימוש:
  python fetch_transparency_urls.py --chain_code SHUFERSAL
  python fetch_transparency_urls.py --all > /tmp/all_urls.json
"""

import argparse, json, os, re, sys
from urllib.parse import urljoin, urlparse
import requests
from lxml import etree

CHAINS_CONFIG = os.path.join(os.path.dirname(__file__), "chains_config.json")

REQUEST_TIMEOUT = 30
HEADERS = {
    "User-Agent": "SuperWaze-ETL/1.0 (price-transparency-scraper; contact@superwaze.co.il)"
}

# ───────────────────────────────────────────────────────────────
# Pattern-specific index parsers
# ───────────────────────────────────────────────────────────────

def _links_from_html(html_text: str, base_url: str, pattern_re: str) -> list[str]:
    """Extract hrefs matching pattern_re from an HTML page."""
    import html as html_mod
    rx = re.compile(pattern_re, re.IGNORECASE)
    found = []
    # Try lxml first
    try:
        tree = etree.fromstring(html_text.encode(), etree.HTMLParser())
        for a in tree.iter("a"):
            href = a.get("href", "")
            if rx.search(href):
                # Decode HTML entities (Azure SAS URLs use & not &amp;)
                found.append(html_mod.unescape(urljoin(base_url, href)))
    except Exception:
        # Fallback: simple regex
        for href in re.findall(r'href=["\']([^"\']+)["\']', html_text):
            if rx.search(href):
                found.append(html_mod.unescape(urljoin(base_url, href)))
    return found


def _cerberus_index(base_url: str, path: str) -> list[str]:
    """
    The 'cerberus' pattern: an HTML page listing GZ/XML file links.
    Shufersal, Victory, Yeinot Bitan, and most cerberus-based chains use this.
    """
    url = base_url.rstrip("/") + path
    try:
        r = requests.get(url, timeout=REQUEST_TIMEOUT, headers=HEADERS)
        r.raise_for_status()
        return _links_from_html(r.text, url, r"\.(xml|gz)(\?|$)")
    except Exception as e:
        print(f"  ⚠️  cerberus_index failed for {url}: {e}", file=sys.stderr)
        return []


def _rami_levy_index(base_url: str, path: str) -> list[str]:
    """
    Rami Levy uses a JSON API that returns {data: [{file_url: "..."}]}.
    """
    url = base_url.rstrip("/") + path
    try:
        r = requests.get(url, timeout=REQUEST_TIMEOUT, headers=HEADERS)
        r.raise_for_status()
        body = r.json()
        # Support both {data:[{file_url}]} and [{url}] formats
        items = body.get("data", body) if isinstance(body, dict) else body
        if isinstance(items, list):
            return [
                item.get("file_url") or item.get("url") or item.get("link", "")
                for item in items
                if isinstance(item, dict)
            ]
    except Exception as e:
        print(f"  ⚠️  rami_levy_index failed for {url}: {e}", file=sys.stderr)
    return []


INDEX_FETCHERS = {
    "cerberus":  _cerberus_index,
    "rami_levy": _rami_levy_index,
}


# ───────────────────────────────────────────────────────────────
# File-type classifier
# ───────────────────────────────────────────────────────────────

def _classify(url: str) -> str | None:
    """Returns 'stores' | 'prices' | 'promos' | None"""
    path = url.split("?")[0].lower()
    fname = path.split("/")[-1]
    if fname.startswith("stores") or "storesfull" in path or "storefull" in path or "branch" in path:
        return "stores"
    if fname.startswith("price") or "pricefull" in path or "price_full" in path:
        return "prices"
    if fname.startswith("promo") or "promosfull" in path or "promo_full" in path or "promotion" in path:
        return "promos"
    return None


def _latest(urls: list[str], file_type: str) -> str | None:
    """Return the most recent URL of a given file type (sort by name desc)."""
    typed = [u for u in urls if _classify(u) == file_type]
    if not typed:
        return None
    return sorted(typed, reverse=True)[0]


# ───────────────────────────────────────────────────────────────
# Main resolver
# ───────────────────────────────────────────────────────────────

def resolve_chain_urls(chain: dict) -> dict:
    """
    Returns {chain_code, stores_url, prices_url, promos_url} for a single chain.
    Tries the index page to find real file URLs.
    """
    code = chain["chain_code"]
    base = chain["transparency_base"]
    pattern = chain.get("url_pattern", "cerberus")
    fetcher = INDEX_FETCHERS.get(pattern, _cerberus_index)

    print(f"  → Resolving {code} ({base}) ...", file=sys.stderr)

    # Discover all links from the stores index (usually has all file types)
    all_links = fetcher(base, chain["stores_path"])

    stores_url  = _latest(all_links, "stores")
    prices_url  = _latest(all_links, "prices")
    promos_url  = _latest(all_links, "promos")

    # If prices/promos weren't on the stores page, try their own index
    if not prices_url:
        price_path = chain.get("prices_path", "").replace("{store_code}", "0")
        links = fetcher(base, price_path)
        prices_url = _latest(links, "prices") or (links[0] if links else None)

    if not promos_url:
        promo_path = chain.get("promos_path", "").replace("{store_code}", "0")
        links = fetcher(base, promo_path)
        promos_url = _latest(links, "promos") or (links[0] if links else None)

    result = {
        "chain_code": code,
        "chain_name": chain.get("chain_name", code),
        "stores_url":  stores_url,
        "prices_url":  prices_url,
        "promos_url":  promos_url,
        "encoding":    chain.get("encoding", "utf-8"),
        "url_pattern": pattern,
    }

    ok = sum(1 for v in [stores_url, prices_url, promos_url] if v)
    print(f"    {'✅' if ok == 3 else '⚠️ '} {code}: found {ok}/3 URLs", file=sys.stderr)
    return result


def load_config() -> list[dict]:
    with open(CHAINS_CONFIG, encoding="utf-8") as f:
        return json.load(f)


def main():
    ap = argparse.ArgumentParser(description="Resolve transparency file URLs for Israeli supermarket chains.")
    ap.add_argument("--chain_code", help="Single chain code (e.g. SHUFERSAL). Omit for --all.")
    ap.add_argument("--all", action="store_true", help="Resolve all configured chains.")
    ap.add_argument("--out", default="-", help="Output file path (default: stdout).")
    args = ap.parse_args()

    chains = load_config()

    if args.chain_code:
        chains = [c for c in chains if c["chain_code"] == args.chain_code]
        if not chains:
            sys.exit(f"Unknown chain_code: {args.chain_code}")
    elif not args.all:
        ap.print_help()
        sys.exit(1)

    results = [resolve_chain_urls(c) for c in chains]

    output = json.dumps(results, ensure_ascii=False, indent=2)
    if args.out == "-":
        print(output)
    else:
        with open(args.out, "w", encoding="utf-8") as f:
            f.write(output)
        print(f"✅ Written to {args.out}", file=sys.stderr)


if __name__ == "__main__":
    main()
