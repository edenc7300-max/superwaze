-- SuperWaze V008: Stochastic Queue Model Infrastructure
-- מוסיף 3 טבלאות חדשות:
--   1. user_store_visits  — ביקור שלם (כניסה → יציאה)
--   2. checkout_events    — אירועי קופה מאושרים (Bayesian prior)
--   3. checkout_lanes     — קופות מזוהות (GMM centroids)

BEGIN;

-- ── 1. user_store_visits ────────────────────────────────────
-- ביקור אחד = כניסה + יציאה + metadata
CREATE TABLE IF NOT EXISTS user_store_visits (
    visit_id          BIGSERIAL       PRIMARY KEY,
    user_id           INT             REFERENCES asp_net_users(id) ON DELETE SET NULL,
    store_id          INT             NOT NULL REFERENCES stores(store_id),
    entered_at        TIMESTAMPTZ     NOT NULL DEFAULT NOW(),
    exited_at         TIMESTAMPTZ,
    cart_mode         BOOLEAN         NOT NULL DEFAULT FALSE,   -- טלפון בעגלה?
    -- GPS כניסה (מדויק — בחוץ)
    entry_lat         DOUBLE PRECISION,
    entry_lon         DOUBLE PRECISION,
    -- GPS יציאה
    exit_lat          DOUBLE PRECISION,
    exit_lon          DOUBLE PRECISION,
    -- סיכום
    total_minutes     DOUBLE PRECISION,
    calibration_count INT             NOT NULL DEFAULT 0  -- כמה מוצרים נוספו = calibration points
);

CREATE INDEX IF NOT EXISTS idx_visits_store      ON user_store_visits(store_id);
CREATE INDEX IF NOT EXISTS idx_visits_entered_at ON user_store_visits(entered_at DESC);

-- ── 2. checkout_events ──────────────────────────────────────
-- אירוע קופה מאושר: משתמש אישר "הגעתי לקופה"
-- זה ה-ground truth לmodel
CREATE TABLE IF NOT EXISTS checkout_events (
    event_id          BIGSERIAL       PRIMARY KEY,
    visit_id          BIGINT          NOT NULL REFERENCES user_store_visits(visit_id),
    store_id          INT             NOT NULL REFERENCES stores(store_id),
    -- מיקום בעת העמידה (GPS גס — עשוי לסטות 8-12 מטר)
    lat               DOUBLE PRECISION,
    lon               DOUBLE PRECISION,
    -- מיקום נרמל (0-1 ביחס לציר כניסה→יציאה)
    norm_x            DOUBLE PRECISION,  -- 0=כניסה, 1=יציאה
    norm_y            DOUBLE PRECISION,
    -- נתוני עמידה
    standing_seconds  INT             NOT NULL,   -- כמה שניות עמד לפני אישור
    checkout_type     VARCHAR(20),                -- regular / express / self / delivery
    actual_wait_min   DOUBLE PRECISION,           -- כמה דקות חיכה (ידני)
    day_of_week       SMALLINT        NOT NULL,   -- 0=ראשון, 6=שבת
    hour_of_day       SMALLINT        NOT NULL,
    -- האם אושר ידנית או אוטומטי
    confirmed_by_user BOOLEAN         NOT NULL DEFAULT TRUE,
    reported_at       TIMESTAMPTZ     NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_checkout_store     ON checkout_events(store_id);
CREATE INDEX IF NOT EXISTS idx_checkout_type      ON checkout_events(store_id, checkout_type);
CREATE INDEX IF NOT EXISTS idx_checkout_location  ON checkout_events(store_id, norm_x, norm_y);
CREATE INDEX IF NOT EXISTS idx_checkout_time      ON checkout_events(store_id, day_of_week, hour_of_day);

-- ── 3. checkout_lanes ───────────────────────────────────────
-- קופות מזוהות ע"י GMM clustering
-- מתעדכן ע"י background job אחרי כל 50 checkout_events חדשים
CREATE TABLE IF NOT EXISTS checkout_lanes (
    lane_id           SERIAL          PRIMARY KEY,
    store_id          INT             NOT NULL REFERENCES stores(store_id),
    lane_type         VARCHAR(20),                -- regular / express / self / unknown
    -- Centroid (מרכז הcluster — ממוצע נרמל)
    centroid_x        DOUBLE PRECISION NOT NULL,
    centroid_y        DOUBLE PRECISION NOT NULL,
    -- Uncertainty (סטיית תקן — גודל "הענן")
    std_x             DOUBLE PRECISION NOT NULL DEFAULT 0.05,
    std_y             DOUBLE PRECISION NOT NULL DEFAULT 0.05,
    -- סטטיסטיקות תור
    avg_wait_min      DOUBLE PRECISION NOT NULL DEFAULT 4.0,
    sample_count      INT             NOT NULL DEFAULT 0,
    -- Bayesian prior: P(קופה פעילה | שעה, יום)
    -- שמור כ-JSON של 7×24 matrix
    activity_prior    JSONB,
    is_active         BOOLEAN         NOT NULL DEFAULT TRUE,
    last_updated      TIMESTAMPTZ     NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_lanes_store ON checkout_lanes(store_id, is_active);

-- ── עדכון queue_reports: הוסף checkout_type ─────────────────
ALTER TABLE queue_reports
    ADD COLUMN IF NOT EXISTS checkout_type  VARCHAR(20),   -- regular/express/self
    ADD COLUMN IF NOT EXISTS visit_id       BIGINT REFERENCES user_store_visits(visit_id);

COMMIT;
