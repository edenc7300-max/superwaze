-- SuperWaze V003: Add store_queue_state table
-- NOTE: Superseded by V001 for fresh installs.
-- This migration exists only for databases that were created with the original V001
-- (which was missing store_queue_state).
-- Safe to re-run — uses IF NOT EXISTS.

CREATE TABLE IF NOT EXISTS store_queue_state (
    store_id            INT              NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
    day_of_week         INT              NOT NULL,
    hour_of_day         INT              NOT NULL,
    mean_minutes        DOUBLE PRECISION NOT NULL,
    median_minutes      DOUBLE PRECISION NOT NULL,
    mad_lower           DOUBLE PRECISION NOT NULL,
    mad_upper           DOUBLE PRECISION NOT NULL,
    recent_report_count INT              NOT NULL,
    last_updated_utc    TIMESTAMPTZ      NOT NULL DEFAULT NOW(),
    PRIMARY KEY(store_id, day_of_week, hour_of_day)
);

CREATE INDEX IF NOT EXISTS idx_store_queue_state_last_updated
    ON store_queue_state (last_updated_utc DESC);

-- Add effective_at_utc and source to queue_reports if missing
ALTER TABLE queue_reports
    ADD COLUMN IF NOT EXISTS effective_at_utc TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    ADD COLUMN IF NOT EXISTS source           INT          NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS idx_queue_reports_store_effective
    ON queue_reports (store_id, effective_at_utc DESC);
