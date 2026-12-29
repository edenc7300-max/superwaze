#!/usr/bin/env bash
# nightly_etl.sh — SuperWaze price import for all chains
# Runs at 04:00 Israel time via cron or GitHub Actions.
#
# Required env:
#   SUPERWAZE_DB  — PostgreSQL connection string
#   (optional) ETL_WORKERS — number of parallel chains (default: 2)
#
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ETL_DIR="$(dirname "$SCRIPT_DIR")/etl"
LOG_DIR="${LOG_DIR:-/var/log/superwaze}"
LOG_FILE="$LOG_DIR/etl_$(date +'%Y%m%d_%H%M%S').log"
WORKERS="${ETL_WORKERS:-2}"

# ── Validate env ───────────────────────────────────────────────
if [[ -z "${SUPERWAZE_DB:-}" ]]; then
  echo "❌ SUPERWAZE_DB is not set" >&2
  exit 1
fi

# ── Logging ───────────────────────────────────────────────────
mkdir -p "$LOG_DIR"
exec > >(tee -a "$LOG_FILE") 2>&1

echo "═══════════════════════════════════════════════════════"
echo "🌙  SuperWaze Nightly ETL  $(date +'%Y-%m-%d %H:%M:%S')"
echo "   workers=$WORKERS  log=$LOG_FILE"
echo "═══════════════════════════════════════════════════════"

# ── Python check ─────────────────────────────────────────────
PYTHON="${PYTHON:-python3}"
"$PYTHON" -c "import psycopg, lxml, requests, rapidfuzz" || {
  echo "❌ Missing Python dependencies. Run: pip install -r $ETL_DIR/requirements.txt"
  exit 1
}

# ── Run ETL ──────────────────────────────────────────────────
"$PYTHON" "$ETL_DIR/import_all_chains.py" \
  --workers "$WORKERS" \
  ${SKIP_PROMOS:+--skip-promos}

EXIT_CODE=$?

echo ""
echo "═══════════════════════════════════════════════════════"
if [[ $EXIT_CODE -eq 0 ]]; then
  echo "✅ ETL completed successfully  $(date +'%H:%M:%S')"
else
  echo "⚠️  ETL completed with errors (exit $EXIT_CODE)  $(date +'%H:%M:%S')"
fi
echo "═══════════════════════════════════════════════════════"

exit $EXIT_CODE
