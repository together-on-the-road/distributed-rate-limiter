#!/usr/bin/env bash
# The project's gate: formatting, then what CI runs (build with warnings as errors, every unit and integration test, the merge
# gate's own tests), then the end-to-end check against docker compose (scripts/e2e.sh).
# Usage: scripts/verify.sh            everything; needs the .NET 10 SDK, Docker, python3, jq, curl 7.68+, perl
#        scripts/verify.sh --fast     skip the e2e step
set -euo pipefail
cd "$(dirname "$0")/.."
export PYTHONDONTWRITEBYTECODE=1
export DOTNET_CLI_UI_LANGUAGE=en   # the test-count check below reads dotnet test's English summary lines

case "$#:${1-}" in
  0: | 1:--fast) ;;
  *) echo "usage: scripts/verify.sh [--fast]" >&2; exit 2 ;;
esac
# The integration tests (Testcontainers) and e2e both need it; say so up front rather than deep inside a test.
docker info >/dev/null 2>&1 || { echo "verify: Docker is not running" >&2; exit 1; }

step() { printf '\n== %s\n' "$1"; }
step "formatting (.editorconfig)"
dotnet format RateLimiter.slnx --verify-no-changes -v q || { echo "verify: run \`dotnet format RateLimiter.slnx\` to fix" >&2; exit 1; }
step "build (warnings are errors)"
dotnet build RateLimiter.slnx -c Release -warnaserror
step "unit and integration tests"
log=$(mktemp); trap 'rm -f "$log"' EXIT
dotnet test RateLimiter.slnx -c Release --no-build | tee "$log"
# As in CI: every test project in the solution ran and passed at least one test (all skipped or none found fails).
expected=$(dotnet sln RateLimiter.slnx list | grep -cE '^tests[/\\].+\.csproj$' || true)
passed=$(grep -cE '^Passed! +- Failed: +0, Passed: +[1-9]' "$log" || true)
if [ "$expected" = 0 ] || [ "$passed" != "$expected" ]; then
  echo "verify: $passed of $expected test projects passed at least one test" >&2; exit 1
fi
step "merge gate script tests"
python3 -m unittest discover -s .github/scripts
if [ "${1-}" != --fast ]; then
  step "end to end, through the load balancer"
  scripts/e2e.sh
fi
printf '\nverify: OK\n'
