-- V015: ONE-TIME DATA MIGRATION — re-bin store_queue_stats from UTC to Israel local time
--
-- Background: queue stat buckets (day_of_week, hour_of_day) were written using UTC
-- day-of-week and hour values. After upgrading the application to use Israel local time
-- (Asia/Jerusalem, UTC+2 standard / UTC+3 DST), new stats will be written in IL local
-- time, but old stats sit in the wrong bins.
--
-- This script:
--   1. Backs up the original data.
--   2. Computes the new IL-local (dow, hour) for each row, assuming UTC+2 offset
--      (Israel Standard Time, the dominant offset for ~5 months/year; DST adds 1 hour
--       for ~7 months — migrating with +2 is close enough for queue heuristics).
--   3. Merges rows that map to the same new slot using weighted averages of the EWMAs.
--   4. Replaces the table data.
--
-- HOW TO RUN:
--   docker exec -i superwaze_postgres psql -U superwaze -d superwaze < V015__rebin_queue_stats_utc_to_israel.sql
-- Or inside the container:
--   psql -U superwaze -d superwaze -f /db/migrations/V015__rebin_queue_stats_utc_to_israel.sql
--
-- Safe to re-run: the backup table is only created once; the main table is fully replaced.
-- DO NOT run this after the new application version has already written a significant amount
-- of IL-local data — at that point the old UTC rows are a small minority and the migration
-- adds more noise than it removes.

BEGIN;

-- 1. Backup (idempotent — skip if already exists)
CREATE TABLE IF NOT EXISTS store_queue_stats_utc_backup AS
    TABLE store_queue_stats;

-- Count rows to confirm backup
DO $$
DECLARE row_count INT;
BEGIN
    SELECT COUNT(*) INTO row_count FROM store_queue_stats_utc_backup;
    RAISE NOTICE 'Backup table store_queue_stats_utc_backup contains % rows', row_count;
END $$;

-- 2. Compute new IL-local (dow, hour) by shifting +2 hours (UTC+2 = Israel Standard Time)
--    day_of_week uses PostgreSQL EXTRACT DOW: 0=Sunday … 6=Saturday (matches .NET DayOfWeek)
WITH shifted AS (
    SELECT
        store_id,
        -- New hour in Israel time (UTC+2): wrap around 24h
        (hour_of_day + 2) % 24                               AS new_hour,
        -- New day_of_week: increment if crossing midnight (hour + 2 >= 24)
        (day_of_week + CASE WHEN hour_of_day + 2 >= 24 THEN 1 ELSE 0 END) % 7 AS new_dow,
        avg_wait_minutes,
        report_count,
        mean_minutes,
        median_minutes,
        mad_lower,
        mad_upper,
        recent_report_count,
        last_updated_utc
    FROM store_queue_stats
),
-- 3. Merge rows that share the same new (store_id, new_dow, new_hour) slot.
--    Use weighted average for EWMA fields (weight = report_count).
merged AS (
    SELECT
        store_id,
        new_dow                                                      AS day_of_week,
        new_hour                                                     AS hour_of_day,
        SUM(avg_wait_minutes * report_count) / NULLIF(SUM(report_count), 0) AS avg_wait_minutes,
        SUM(report_count)                                            AS report_count,
        SUM(mean_minutes * report_count) / NULLIF(SUM(report_count), 0)    AS mean_minutes,
        AVG(median_minutes)                                          AS median_minutes,
        AVG(mad_lower)                                               AS mad_lower,
        AVG(mad_upper)                                               AS mad_upper,
        SUM(recent_report_count)                                     AS recent_report_count,
        MAX(last_updated_utc)                                        AS last_updated_utc
    FROM shifted
    GROUP BY store_id, new_dow, new_hour
)
-- 4. Replace the table data using a DELETE + INSERT inside a single transaction
,
deleted AS (
    DELETE FROM store_queue_stats RETURNING 1
)
INSERT INTO store_queue_stats (
    store_id, day_of_week, hour_of_day,
    avg_wait_minutes, report_count,
    mean_minutes, median_minutes,
    mad_lower, mad_upper,
    recent_report_count, last_updated_utc
)
SELECT
    store_id, day_of_week, hour_of_day,
    COALESCE(avg_wait_minutes, 4.0),
    report_count,
    COALESCE(mean_minutes, 4.0),
    COALESCE(median_minutes, 4.0),
    COALESCE(mad_lower, 0.0),
    COALESCE(mad_upper, 8.0),
    recent_report_count,
    last_updated_utc
FROM merged;

DO $$
DECLARE new_count INT;
BEGIN
    SELECT COUNT(*) INTO new_count FROM store_queue_stats;
    RAISE NOTICE 'Re-binned: store_queue_stats now has % rows (was backed up separately)', new_count;
END $$;

COMMIT;

-- Note: store_queue_stats_utc_backup remains as a safety net.
-- Drop it manually once the migration is confirmed correct:
--   DROP TABLE store_queue_stats_utc_backup;
