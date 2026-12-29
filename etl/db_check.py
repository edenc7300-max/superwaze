#!/usr/bin/env python3
"""Check the Python ETL database connection before running imports."""

import os
import sys

import psycopg


def main() -> None:
    url = os.getenv("SUPERWAZE_DB")
    if not url:
        sys.exit("Missing SUPERWAZE_DB")

    try:
        with psycopg.connect(url, connect_timeout=10) as conn:
            with conn.cursor() as cur:
                cur.execute(
                    """
                    SELECT
                        current_database(),
                        current_user,
                        COUNT(*) FILTER (WHERE table_name = 'store_chains')
                    FROM information_schema.tables
                    WHERE table_schema = 'public'
                    """
                )
                db_name, user_name, has_store_chains = cur.fetchone()
    except Exception as exc:
        sys.exit(f"DB connection failed: {exc}")

    if not has_store_chains:
        sys.exit("DB connection OK, but schema is missing store_chains")

    print(f"DB connection OK: database={db_name} user={user_name}")


if __name__ == "__main__":
    main()
