#!/usr/bin/env bash
# Stop hook: once a turn ends, apply the IDE's suggestions (severity info and up: unnecessary usings, collection
# expressions, pattern matching, ...) to the C# files that differ from HEAD, by .editorconfig.
# It runs at Stop, not after every edit, so a using added a step before the code that needs it isn't stripped.
# About 5 s, and only when a .cs file changed. Fixes that have no code fix (e.g. ASP0027) are left as they are.
cd "${CLAUDE_PROJECT_DIR:-$(dirname "$0")/../..}" || exit 0
files=()
while IFS= read -r f; do [ -f "$f" ] && files+=("$f"); done < <(
  { git diff --name-only HEAD -- '*.cs'; git ls-files --others --exclude-standard -- '*.cs'; } 2>/dev/null | sort -u)
[ ${#files[@]} -eq 0 ] && exit 0
dotnet format RateLimiter.slnx --severity info --include "${files[@]}" -v q >/dev/null 2>&1 \
  || echo "cleanup.sh: dotnet format failed on ${files[*]}" >&2
exit 0
