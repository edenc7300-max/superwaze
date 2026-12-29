#!/usr/bin/env python3
"""Run the importer declared in chains_config.json for one or more chains."""

import argparse
import json
import os
import shlex
import subprocess
import sys
from pathlib import Path


ETL_DIR = Path(__file__).parent
CHAINS_CONFIG = ETL_DIR / "chains_config.json"


def db_url() -> str:
    value = os.getenv("SUPERWAZE_DB")
    if not value:
        sys.exit("Missing SUPERWAZE_DB")
    return value


def load_chains() -> list[dict]:
    return json.loads(CHAINS_CONFIG.read_text(encoding="utf-8-sig"))


def run_importer(chain: dict, extra_args: list[str]) -> bool:
    importer = chain.get("importer")
    if not importer:
        print(f"SKIP {chain['chain_code']}: no importer")
        return False

    parts = shlex.split(importer)
    script = ETL_DIR / parts[0]
    cmd = [sys.executable, str(script), *parts[1:], *extra_args]
    print(f"\n=== {chain['chain_code']} ===")
    print(" ".join(shlex.quote(x) for x in cmd))
    result = subprocess.run(cmd, env={**os.environ, "SUPERWAZE_DB": db_url()})
    return result.returncode == 0


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--chain", help="Single chain code to import")
    parser.add_argument("--all-supported", action="store_true", help="Run all supported chains")
    parser.add_argument("--max-stores", type=int)
    parser.add_argument("--skip-promos", action="store_true")
    parser.add_argument("--discover-only", action="store_true")
    args = parser.parse_args()

    if not args.chain and not args.all_supported:
        sys.exit("Use --chain CHAIN_CODE or --all-supported")

    extra: list[str] = []
    if args.max_stores is not None:
        extra += ["--max-stores", str(args.max_stores)]
    if args.skip_promos:
        extra.append("--skip-promos")
    if args.discover_only:
        extra.append("--discover-only")

    chains = load_chains()
    if args.chain:
        selected = [c for c in chains if c.get("chain_code") == args.chain.upper()]
    else:
        selected = [c for c in chains if c.get("status") == "supported" and c.get("importer")]

    if not selected:
        sys.exit("No matching chains")

    ok = 0
    for chain in selected:
        if run_importer(chain, extra):
            ok += 1

    print(f"\nSummary: ok={ok} failed={len(selected) - ok} total={len(selected)}")
    if ok != len(selected):
        sys.exit(1)


if __name__ == "__main__":
    main()
