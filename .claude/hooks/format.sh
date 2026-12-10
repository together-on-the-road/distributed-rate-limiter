#!/usr/bin/env bash
# PostToolUse hook (Edit/Write/MultiEdit): format the C# file that was just changed, by .editorconfig.
# Whitespace only (indentation, spacing, line breaks, final newline), about 1 s; the full check, style and using
# order included, is `dotnet format --verify-no-changes` in scripts/verify.sh.
f=$(python3 -c 'import json, sys; print(json.load(sys.stdin).get("tool_input", {}).get("file_path", ""))' 2>/dev/null) || exit 0
case "$f" in *.cs) ;; *) exit 0 ;; esac
[ -f "$f" ] || exit 0
cd "${CLAUDE_PROJECT_DIR:-$(dirname "$0")/../..}" || exit 0
dotnet format whitespace --folder --include "$f" -v q >/dev/null 2>&1 || echo "format.sh: dotnet format failed on $f" >&2
exit 0
