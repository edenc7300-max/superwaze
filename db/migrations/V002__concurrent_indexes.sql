-- SuperWaze V002: CONCURRENTLY indexes
-- Must run OUTSIDE a transaction block (no BEGIN/COMMIT).
-- Run: psql -d superwaze -f db/migrations/V002__concurrent_indexes.sql
--
-- These improve queue query performance without locking the table.

CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_queue_reports_store_effective_covering
    ON queue_reports (store_id, effective_at_utc DESC)
    INCLUDE (actual_wait_min, wait_level);

CREATE INDEX CONCURRENTLY IF NOT EXISTS idx_queue_reports_reported_covering
    ON queue_reports (store_id, reported_at DESC)
    INCLUDE (actual_wait_min, wait_level);
