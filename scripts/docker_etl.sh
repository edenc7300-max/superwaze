#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(dirname "$SCRIPT_DIR")"
ETL_DIR="$ROOT_DIR/etl"
WORKERS="${ETL_WORKERS:-2}"

export SUPERWAZE_DB="${SUPERWAZE_DB:-postgresql://postgres:postgres@postgres:5432/superwaze}"

python "$ETL_DIR/db_check.py"

if [[ "$#" -gt 0 ]]; then
  python "$ETL_DIR/run_chain_import.py" "$@"
else
  echo "ETL container is ready."
  echo "Run: ./scripts/docker_etl.sh --chain RAMI_LEVY"
  echo "Or:  ./scripts/docker_etl.sh --all-supported --skip-promos"
fi
