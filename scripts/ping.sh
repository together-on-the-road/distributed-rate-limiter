#!/usr/bin/env bash
# Usage: scripts/ping.sh [api-key] [count] [base-url]
# Fires <count> requests through the load balancer; prints status, instance and rate-limit headers.
set -euo pipefail
KEY="${1:-free-key-1}"; COUNT="${2:-15}"; BASE="${3:-http://localhost:8088}"
for i in $(seq 1 "$COUNT"); do
  curl -s -o /dev/null -D - -H "X-Api-Key: $KEY" "$BASE/api/ping" \
    | awk -v i="$i" '{sub(/\r$/,"")} NR==1{code=$2} tolower($1) ~ /^(x-instance-id|x-ratelimit-limit|x-ratelimit-remaining|retry-after):$/ {h=h" "$1$2} END{print i": "code h}'
done
