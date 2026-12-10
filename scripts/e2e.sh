#!/usr/bin/env bash
# End-to-end check of the task's requirements against the real stack: docker compose (Redis, 3 API replicas,
# nginx), every request through the load balancer. Starts its own stack under its own project name on a free
# port, so it doesn't touch a `docker compose up` you already have running, and removes it on exit (also on
# failure or Ctrl-C).
#
# Usage: scripts/e2e.sh              needs docker (compose v2), curl 7.68+, perl
#        KEEP=1 scripts/e2e.sh       leave the stack running afterwards
# Exit:  0 all checks passed, 1 a check failed, 2 the stack did not start, 130/143 interrupted.
set -uo pipefail
cd "$(dirname "$0")/.."

PROJECT="rl-e2e-$$"
BASE=""
PASSED=0
FAILED=0

UP_PID=""
UP_LOG=$(mktemp)

compose() { docker compose -p "$PROJECT" "$@"; }
# Run a command in its own process group, out of reach of a Ctrl-C meant for this script, and wait for it.
detached() { perl -e 'setpgrp(0, 0); exec @ARGV' "$@" & wait $!; }
leftovers() { docker ps -aq --filter "label=com.docker.compose.project=$PROJECT"; docker images -q "$PROJECT-*"; }
cleanup() {
  # Ignore further Ctrl-C, so a second one can't cut the cleanup short.
  trap '' INT TERM PIPE
  trap - EXIT
  rm -f "$UP_LOG"
  if [ "${KEEP:-}" = 1 ]; then
    echo "stack left running at $BASE; remove it with: docker compose -p $PROJECT down -v --rmi local"
    return
  fi
  echo "removing stack $PROJECT" 2>/dev/null
  # Interrupted during startup: stop `compose up` first, or it may create containers after `down` has run.
  if [ -n "$UP_PID" ]; then kill -TERM -- "-$UP_PID" 2>/dev/null; wait "$UP_PID" 2>/dev/null; fi
  for i in 1 2 3 4 5; do
    detached docker compose -p "$PROJECT" down -v --rmi local --remove-orphans >/dev/null 2>&1
    [ -z "$(leftovers)" ] && return
    sleep 2
  done
  echo "could not remove everything; run: docker compose -p $PROJECT down -v --rmi local" >&2
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 141' PIPE
trap 'exit 143' TERM

now() { perl -MTime::HiRes=time -e 'printf "%.3f\n", time'; }
# Float arithmetic/comparison: calc '<expr>' prints the value, holds '<cond>' succeeds when true.
calc() { perl -e "printf '%.3f', $1"; }
holds() { perl -e "exit(($1) ? 0 : 1)"; }
# The position of a timestamp within its second, relative to second $2: "+0.712", "+1.170".
offset() { perl -e "printf '+%.3f', $1 - int($2)"; }

pass() { PASSED=$((PASSED + 1)); printf '  PASS  %s\n' "$1"; }
fail() { FAILED=$((FAILED + 1)); printf '  FAIL  %s\n        %s\n' "$1" "$2"; }
note() { printf '        (%s)\n' "$1"; }
summary() { printf '\n%d passed, %d failed\n' "$PASSED" "$FAILED"; }
# Each section starts by checking that the balancer still answers; if it doesn't, later checks would only fail
# for that reason, so stop there.
section() {
  printf '\n%s\n' "$1"
  [ -z "$BASE" ] && return
  local s; read -r s _ _ _ _ <<<"$(call "" /health)"
  if [ "$s" != 200 ]; then
    fail "load balancer answers /health" "got ${s/000/no answer}; stopping here"; summary; exit 1
  fi
}

# call [key] [path] → "status instance limit remaining retry-after", "-" for a missing header, 000 for no answer.
call() {
  local key="${1-}" path="${2:-/api/ping}"
  curl -s -o /dev/null -D - --max-time "${CALL_TIMEOUT:-5}" ${key:+-H "X-Api-Key: $key"} "$BASE$path" \
    | awk '{ sub(/\r$/, ""); h = tolower($1) }
           NR == 1 { s = $2 }
           h == "x-instance-id:" { i = $2 }
           h == "x-ratelimit-limit:" { l = $2 }
           h == "x-ratelimit-remaining:" { r = $2 }
           h == "retry-after:" { a = $2 }
           END { print (s ? s : "000"), (i ? i : "-"), (l != "" ? l : "-"), (r != "" ? r : "-"), (a != "" ? a : "-") }'
}

# burst key n → n requests at once from one curl process (parallel connections); prints how many got 200, then
# how many got 429, one per line.
burst() {
  local args=() i
  for i in $(seq 1 "$2"); do args+=(-o /dev/null "$BASE/api/ping"); done
  curl -s --parallel --parallel-immediate --parallel-max "$2" --max-time "${CALL_TIMEOUT:-10}" -w '%{http_code}\n' \
    -H "X-Api-Key: $1" "${args[@]}" \
    | awk '$1 == 200 { ok++ } $1 == 429 { rej++ } END { print ok + 0; print rej + 0 }'
}

# Wait until the window of every key used so far has slid past (Free and Pro windows are 1 s).
fresh_window() { sleep 1.1; }

# ---------------------------------------------------------------------------------------------------------------
echo "starting stack $PROJECT (Redis, 3 API replicas, nginx) ..."
# In its own process group (see cleanup), in the background so that Ctrl-C is handled at once.
LB_PORT=0 perl -e 'setpgrp(0, 0); exec @ARGV' docker compose -p "$PROJECT" up -d --build --wait --wait-timeout 300 >"$UP_LOG" 2>&1 &
UP_PID=$!
wait "$UP_PID"; up_status=$?; UP_PID=""
if [ "$up_status" != 0 ]; then
  echo "the stack did not start:"
  tail -40 "$UP_LOG"
  compose logs --tail 20 2>&1
  exit 2
fi
BASE="http://127.0.0.1:$(compose port lb 80 | sed 's/.*://')"
echo "load balancer at $BASE"

section "/health and key lookup (§5)"
read -r s _ l _ _ <<<"$(call "" /health)"
[ "$s" = 200 ] && [ "$l" = - ] && pass "/health → 200 without a key, not rate limited" \
  || fail "/health → 200 without a key" "got status $s, X-RateLimit-Limit $l"
for key in "" "no-such-key" "FREE-KEY-1"; do
  read -r s _ _ _ _ <<<"$(call "$key")"
  [ "$s" = 401 ] && pass "key '${key:-<none>}' → 401" || fail "key '${key:-<none>}' → 401" "got $s"
done

section "Headers, one budget across all instances, 429, honest Retry-After (§3, §4)"
# Sequential calls with one Free key: the balancer spreads them over the replicas, the Remaining count still
# falls by one each time, and call 11 is rejected. Must fit in one window, so retried if the machine is slow.
for attempt in 1 2 3; do
  t0=$(now); seen=""; limits=""; remaining=""; instances=""
  for i in 1 2 3 4 5 6 7 8 9 10 11; do
    read -r s inst l r a <<<"$(call free-key-2)"
    seen="$seen $s"; limits="$limits $l"; remaining="$remaining $r"; instances="$instances $inst"
  done
  elapsed=$(calc "$(now) - $t0")
  holds "$elapsed < 0.9" && break
  case "$seen" in *000*) break ;; esac   # no answer at all: retrying won't help
  [ "$attempt" = 3 ] || { note "11 calls took ${elapsed}s, more than one window; retrying"; fresh_window; }
done
distinct=$(printf '%s\n' $instances | grep -v '^-$' | sort -u | wc -l | tr -d ' ')
[ "$seen" = " 200 200 200 200 200 200 200 200 200 200 429" ] && pass "Free key: 10 × 200, then 429 (in ${elapsed}s)" \
  || fail "Free key: 10 × 200, then 429" "statuses:$seen in ${elapsed}s"
[ "$limits" = " 10 10 10 10 10 10 10 10 10 10 10" ] && pass "X-RateLimit-Limit: 10 (Free) on every response" \
  || fail "X-RateLimit-Limit: 10 (Free) on every response" "limits:$limits"
[ "$remaining" = " 9 8 7 6 5 4 3 2 1 0 0" ] && pass "X-RateLimit-Remaining 9 → 0, and 0 on the 429" \
  || fail "X-RateLimit-Remaining 9 → 0, and 0 on the 429" "remaining:$remaining"
[ "$distinct" -ge 3 ] && pass "served by $distinct instances (the falling Remaining above is their shared budget)" \
  || fail "served by at least 3 instances" "X-Instance-Id seen:$instances"
if [ "$s" = 429 ] && [ "$a" != - ] && [ "$a" -ge 1 ]; then
  # Whole seconds rounded up, and never more than the 1 s window.
  [ "$a" = 1 ] && pass "429 carries Retry-After: 1" || fail "429 carries Retry-After: 1" "Retry-After $a is longer than the 1 s window"
  sleep "$a"
  read -r s2 _ _ _ _ <<<"$(call free-key-2)"
  [ "$s2" = 200 ] && pass "waited Retry-After ($a s), retry → 200" || fail "waited Retry-After ($a s), retry → 200" "got $s2"
else
  fail "429 carries Retry-After" "status $s, Retry-After $a"
fi

section "Plans under concurrent load: nothing slips through a race (§1, correctness)"
fresh_window
for spec in "free-key-1 10 50" "pro-key-1 100 150"; do
  read -r key limit n <<<"$spec"
  # Exact only while the whole burst fits in one window; a slower burst may legitimately get more through,
  # so it is retried, and never passed on a looser bound.
  for attempt in 1 2 3 4 5; do
    t0=$(now); { read -r ok; read -r rejected; } <<<"$(burst "$key" "$n")"; elapsed=$(calc "$(now) - $t0")
    holds "$elapsed < 1" && break
    [ "$attempt" = 5 ] || { note "burst took ${elapsed}s, more than one window; retrying"; fresh_window; }
  done
  if holds "$elapsed < 1"; then
    [ "$ok" = "$limit" ] && [ "$rejected" = $((n - limit)) ] \
      && pass "$key: $n concurrent → exactly $limit × 200, $rejected × 429 (in ${elapsed}s)" \
      || fail "$key: $n concurrent → exactly $limit × 200" "got $ok × 200, $rejected × 429 in ${elapsed}s"
  else
    fail "$key: $n concurrent → exactly $limit × 200" "the burst never fit in one window (last: ${elapsed}s), so it can't be checked; machine too busy?"
  fi
  # Right after the burst the key is out of budget.
  read -r s1 _ l1 r1 a1 <<<"$(call "$key")"
  [ "$s1" = 429 ] && [ "$l1" = "$limit" ] && [ "$r1" = 0 ] && [ "$a1" = 1 ] \
    && pass "$key after its burst → 429, Limit $limit, Remaining 0, Retry-After 1" \
    || fail "$key after its burst → 429, Limit $limit, Remaining 0, Retry-After 1" "status $s1, limit $l1, remaining $r1, Retry-After $a1"
  if [ "$key" = free-key-1 ]; then
    # ... while another key on the same plan is not.
    read -r s2 _ _ _ _ <<<"$(call free-key-2)"
    [ "$s2" = 200 ] && pass "free-key-2 on the same plan still → 200 (its own budget)" \
      || fail "free-key-2 on the same plan still → 200 (its own budget)" "got $s2"
  fi
done
read -r s _ l r _ <<<"$(call pro-key-2)"
[ "$s" = 200 ] && [ "$l" = 100 ] && [ "$r" = 99 ] && pass "pro-key-2: X-RateLimit-Limit: 100, Remaining: 99 (Pro)" \
  || fail "pro-key-2: X-RateLimit-Limit: 100, Remaining: 99 (Pro)" "status $s, limit $l, remaining $r"

section "Sliding window, not fixed: a new clock second does not reset the budget (§2)"
fresh_window
for attempt in 1 2 3 4 5; do
  # 10 requests at about hh:mm:ss.70, then one at the next second's .15: a new clock second (a fixed window
  # would allow it) but less than 1 s after the 10 (a sliding window must reject it).
  sleep "$(perl -MTime::HiRes=time -e '$f = time - int(time); printf "%.3f", ($f < 0.70 ? 0.70 - $f : 1.70 - $f)')"
  t0=$(now); { read -r ok; read -r _; } <<<"$(burst free-key-1 10)"; t1=$(now)
  sleep "$(calc "int($t0) + 1.15 - $(now)")" 2>/dev/null
  t2=$(now); read -r s _ _ _ a <<<"$(call free-key-1)"; t3=$(now)
  holds "int($t1) == int($t0) && int($t2) == int($t0) + 1 && $t3 - $t0 < 0.95" && break
  [ "$attempt" = 5 ] || { note "timing missed: 10 sent at $(offset "$t0" "$t0")..$(offset "$t1" "$t0") s, probe at $(offset "$t2" "$t0")..$(offset "$t3" "$t0") s; retrying"; fresh_window; }
done
if holds "int($t1) == int($t0) && int($t2) == int($t0) + 1 && $t3 - $t0 < 0.95"; then
  if [ "$ok" != 10 ]; then
    fail "10 × 200, then 429 in the next clock second" "only $ok of the 10 got 200: the budget was not free 1.1 s after the last use (the window is not 1 s?)"
  else
    [ "$s" = 429 ] \
      && pass "10 × 200 at second $(offset "$t0" "$t0"), next request at $(offset "$t2" "$t0") (new clock second) → 429" \
      || fail "10 × 200, then 429 in the next clock second" "got 10 × 200, then $s"
  fi
else
  fail "10 × 200, then 429 in the next clock second" "could not place the requests across a second boundary in 5 tries; machine too busy?"
fi

section "The window is 1 second: not shorter, not longer (§1)"
fresh_window
for attempt in 1 2 3 4 5; do
  # 10 requests at t0; at t0 + 0.85 s they are still in a 1 s window (429), and 1.05 s after the last of them
  # they have all left it (10 × 200 again).
  t0=$(now); { read -r ok1; read -r _; } <<<"$(burst free-key-1 10)"; t1=$(now)
  sleep "$(calc "$t0 + 0.85 - $(now)")" 2>/dev/null
  read -r s _ _ _ _ <<<"$(call free-key-1)"; t2=$(now)
  sleep "$(calc "$t1 + 1.05 - $(now)")" 2>/dev/null
  { read -r ok2; read -r _; } <<<"$(burst free-key-1 10)"; t3=$(now)
  holds "$t2 - $t0 < 0.98 && $t3 - $t1 < 1.9" && break
  [ "$attempt" = 5 ] || { note "timing missed: probe answered at +$(calc "$t2 - $t0") s after the 10; retrying"; fresh_window; }
done
if ! holds "$t2 - $t0 < 0.98 && $t3 - $t1 < 1.9"; then
  fail "the window is 1 s" "could not time the probes in 5 tries; machine too busy?"
else
  [ "$ok1" = 10 ] && [ "$s" = 429 ] && pass "10 × 200, then 0.85 s later still 429 (the window is not shorter)" \
    || fail "10 × 200, then 0.85 s later still 429" "got $ok1 × 200, then $s (the window is not 1 s, or the budget was not free when this started)"
  [ "$ok2" = 10 ] && pass "1.05 s after the last of them: 10 × 200 again (the window is not longer)" \
    || fail "1.05 s after the last of them: 10 × 200 again" "got $ok2 × 200 (the window is not 1 s?)"
fi

section "Redis unreachable: fail closed (design choice, not a task requirement)"
compose stop redis >/dev/null 2>&1
# The Redis client gives up on a lost connection after its 5 s command timeout, so allow more than that per call.
codes=""; t0=$(now)
for i in 1 2; do read -r s _ l r a <<<"$(CALL_TIMEOUT=15 call pro-key-2)"; codes="$codes $s"; done
[ "$codes" = " 503 503" ] && [ "$l" = 100 ] && [ "$r" = 0 ] && [ "$a" = 1 ] \
  && pass "Redis stopped → 503, Limit 100, Remaining 0, Retry-After: 1, never an unlimited 200 ($(calc "$(now) - $t0")s for 2 calls)" \
  || fail "Redis stopped → 503 with Limit 100, Remaining 0, Retry-After: 1" "statuses:$codes, limit $l, remaining $r, Retry-After $a"
compose start redis >/dev/null 2>&1
for i in $(seq 1 30); do read -r s _ _ _ _ <<<"$(call pro-key-2)"; [ "$s" = 200 ] && break; sleep 1; done
[ "$s" = 200 ] && pass "Redis back → 200 again (after ~${i}s)" || fail "Redis back → 200 again" "still $s after 30 s"

summary
[ "$FAILED" = 0 ]
