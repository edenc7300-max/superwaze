# ─────────────────────────────────────────────────────────────────
# hebrew_nlp.py — V18 (food-and-dining integration)
# ─────────────────────────────────────────────────────────────────
# שינויים מ-V17:
#   1. find_best_product_match תומך ב-manufacturer כשדה נוסף
#   2. is_private_label_barcode — זיהוי ברקוד פנימי (מתחיל ב-2)
# ─────────────────────────────────────────────────────────────────

import re
from rapidfuzz import fuzz

STOP_WORDS = {"מארז", "חדש", "בלעדי", "מבצע", "מוצר", "מהדרין", "פרימיום", "שקית", "קופסה", "בקבוק"}
PREFIXES = ("ה", "ו", "ב", "ל", "מ", "ש")
UNIT_PATTERNS = [
    (r"(?:ק\"?ג|קג|קילו(?:גרם)?)", "kg"),
    (r"(?:גרם|ג')", "g"),
    (r"(?:ליטר)", "l"),
    (r"(?:מ\"?ל|מל)", "ml"),
    (r"(?:אחוז)", "%")
]


def _strip_prefix(w: str) -> str:
    return w[1:] if len(w) >= 2 and w[0] in PREFIXES else w


def normalize_hebrew_product_name(text: str) -> str:
    t = (text or "").replace("״", "").replace("׳", "'")
    t = re.sub(r"[^\w\s\"'%.-]", " ", t, flags=re.UNICODE)
    t = re.sub(r"\s+", " ", t).strip().lower()
    for pat, rep in UNIT_PATTERNS:
        t = re.sub(pat, rep, t)
    t = re.sub(r"(\d)\s+(kg|g|ml|l)", r"\1\2", t)
    tokens = []
    for w in t.split():
        w = _strip_prefix(w)
        if w in STOP_WORDS:
            continue
        tokens.append(w)
    return " ".join(tokens)


def _extract_unit(s: str):
    m = re.search(r"(\d+(?:\.\d+)?)(kg|g|ml|l)", s)
    if not m:
        return None
    return (float(m.group(1)), m.group(2))


def is_private_label_barcode(barcode: str) -> bool:
    """
    V18: ברקוד שמתחיל ב-2 הוא ברקוד פנימי של הרשת (לא EAN-13 סטנדרטי).
    מקור: chain-feeds.md שורה 114
    מוצרים כאלה לא אמורים להשתפר ב-cross-chain matching.
    """
    return bool(barcode) and barcode.startswith("2")


def find_best_product_match(
    source_name: str,
    target_list: list[str],
    min_score: int = 70,
    source_manufacturer: str | None = None,
    target_manufacturers: list[str | None] | None = None,
):
    """
    V18: תומך ב-manufacturer כשדה נוסף לשיפור דיוק.
    מקור: SKILL.md Step 3 — "Item name + manufacturer (fuzzy matching)"

    אם manufacturer תואם → בונוס +10 לציון
    אם manufacturer שונה במפורש → קנס -15
    """
    src = normalize_hebrew_product_name(source_name)
    src_u = _extract_unit(src)

    src_manu = normalize_hebrew_product_name(source_manufacturer) if source_manufacturer else None

    best = None
    best_score = -1
    for i, t in enumerate(target_list):
        norm = normalize_hebrew_product_name(t)
        score = fuzz.token_sort_ratio(src, norm)

        # Unit mismatch penalty
        tgt_u = _extract_unit(norm)
        if score >= 88 and src_u and tgt_u and src_u[1] != tgt_u[1]:
            score -= 30

        # V18: manufacturer bonus/penalty
        if src_manu and target_manufacturers and i < len(target_manufacturers):
            tgt_manu = normalize_hebrew_product_name(target_manufacturers[i]) if target_manufacturers[i] else None
            if tgt_manu:
                manu_sim = fuzz.ratio(src_manu, tgt_manu)
                if manu_sim >= 80:
                    score += 10   # Same manufacturer → boost
                elif manu_sim < 40:
                    score -= 15   # Different manufacturer → penalize

        if score > best_score:
            best_score = score
            best = t

    if best_score < min_score:
        return None, best_score
    return best, best_score
