-- SuperWaze V009: Shopping List Item Status + Checkout Intent
--
-- שני שינויים:
--   1. shopping_list_items: הוסף item_status
--      pending   — לא נרכש עדיין (ברירת מחדל)
--      checked   — נרכש
--      not_found — לא נמצא בסניף (נתון לזמינות מלאי)
--
--   2. user_store_visits: הוסף heading_to_checkout_at
--      timestamp שבו המשתמש לחץ "הולך לקופה"
--      null = לא לחץ עדיין

BEGIN;

ALTER TABLE shopping_list_items
    ADD COLUMN IF NOT EXISTS item_status VARCHAR(20) NOT NULL DEFAULT 'pending';

-- ודא ערכים חוקיים בלבד
ALTER TABLE shopping_list_items
    ADD CONSTRAINT chk_item_status
    CHECK (item_status IN ('pending', 'checked', 'not_found'));

-- אינדקס לשאילתות "כמה פריטים not_found בסניף X"
CREATE INDEX IF NOT EXISTS idx_list_items_status
    ON shopping_list_items(list_id, item_status);

-- user_store_visits: מתי החליט "הולך לקופה"
ALTER TABLE user_store_visits
    ADD COLUMN IF NOT EXISTS heading_to_checkout_at TIMESTAMPTZ;

-- אינדקס: כמה זמן בממוצע בין כניסה לכוונת קופה
CREATE INDEX IF NOT EXISTS idx_visits_heading
    ON user_store_visits(store_id, heading_to_checkout_at)
    WHERE heading_to_checkout_at IS NOT NULL;

COMMIT;
