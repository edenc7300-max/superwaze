-- SuperWaze V007: Promo Stacking Mode
-- מוסיף stacking_mode לטבלת promotions כדי לאפשר כפל מבצעים מבוקר.
--
-- EXCLUSIVE  — מבצע בלעדי: לא ניתן לשלב עם מבצעים אחרים.
--              דוגמה: "3 ב-₪10" — נבחר בלבד אם הוא החיסכון הגדול ביותר.
--
-- ADDITIVE   — מבצע נוסף: מוחל על גבי המחיר שכבר הוזל.
--              דוגמה: 5% הנחת מועדון שתמיד מתווספת בנוסף לכל מבצע אחר.
--
-- כלל הפעלה:
--   1. בחר EXCLUSIVE אחד (הגדול ביותר) → חשב מחיר ביניים
--   2. הפעל כל ה-ADDITIVE על גבי מחיר הביניים — לפי הסדר (DESC savings)

BEGIN;

ALTER TABLE promotions
    ADD COLUMN IF NOT EXISTS stacking_mode VARCHAR(20) NOT NULL DEFAULT 'EXCLUSIVE';

-- מבצעי מועדון (ClubPrice / is_member_only) — ADDITIVE מטבעם
UPDATE promotions
SET stacking_mode = 'ADDITIVE'
WHERE is_member_only = TRUE;

-- מבצעי אחוז הנחה קטנים (≤10%) — בדרך כלל ADDITIVE
UPDATE promotions
SET stacking_mode = 'ADDITIVE'
WHERE promo_type = 'PCT_OFF'
  AND discount_pct <= 10
  AND is_member_only = FALSE;

COMMIT;

-- אינדקס עדכון (כולל stacking_mode לביצועים)
CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_promotions_stacking
    ON promotions (store_id, product_id, stacking_mode, is_active)
    WHERE is_active = TRUE;
