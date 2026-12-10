#!/usr/bin/env bash
# Usage: scripts/burst.sh [api-key] [parallel-requests] [base-url]
# Fires requests concurrently and counts status codes: for a Free key, 50 parallel → expect exactly 10 × 200.
set -euo pipefail
KEY="${1:-free-key-1}"; N="${2:-50}"; BASE="${3:-http://localhost:8088}"
seq 1 "$N" | xargs -P "$N" -I{} curl -s -o /dev/null -w '%{http_code}\n' -H "X-Api-Key: $KEY" "$BASE/api/ping" \
  | sort | uniq -c
