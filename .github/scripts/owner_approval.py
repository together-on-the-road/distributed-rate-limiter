#!/usr/bin/env python3
"""Owner-approval judge for the `owner-approval` gate (.github/workflows/owner-approval.yml).

Approved when at least one PR conversation comment, written by the owner directly (not through
a GitHub App acting with the owner's token) and edited by nobody but the owner, contains the PR's
current head SHA: all 40 hex characters, or a prefix of at least 12 of them, standing as a word of
its own. A comment naming an older commit approves nothing, so every push needs a fresh comment. A comment someone else edited never counts: anyone with write
access (or a workflow token) can edit the owner's comment to name a new commit.

Usage: owner_approval.py <comments.jsonl> <head_sha> <owner_login>
  comments.jsonl: one JSON object per line, {"user": <author login>, "via_app": <slug of the GitHub
  App the comment was posted through, or null>, "editor": <login of the last
  editor, or null if never edited>, "editors": [<login or null for every entry of the comment's
  edit history>], "body": <text>}, as the API returns them now (an edited comment has its new body;
  a deleted one is gone).
Prints a one-line verdict (fit for a commit status description). Exit 0 = approved, 1 = not, 2 = bad input.
Standard library only, so it runs on a bare runner image.
"""

from __future__ import annotations

import json
import re
import sys

# 12, not git's usual 7: a commit whose sha starts with 7 chosen hex digits takes minutes to
# generate (about 2**28 tries), so a 7-digit approval could be reused for a crafted later commit.
# 12 digits take about 2**48 tries.
MIN_PREFIX = 12
# A run of hex digits not glued to other word characters (any script): "sha 1a2b3c4d." matches,
# "x1a2b3c4d" and "é1a2b3c4d" do not.
_HEX_WORD = re.compile(r"(?<!\w)[0-9a-fA-F]{%d,40}(?!\w)" % MIN_PREFIX)
_SHA = re.compile(r"[0-9a-f]{40}")


def names_sha(body: str, head_sha: str) -> bool:
    """True if body names head_sha in full or by a prefix of at least MIN_PREFIX hex digits."""
    for token in _HEX_WORD.findall(body):
        token = token.lower()
        if len(token) >= MIN_PREFIX and head_sha.startswith(token):
            return True
    return False


def judge(comments: list[dict], head_sha: str, owner: str) -> tuple[bool, str]:
    head_sha = head_sha.lower()
    if not _SHA.fullmatch(head_sha):
        raise ValueError(f"head sha is not 40 hex characters: {head_sha!r}")
    if not owner:
        raise ValueError("owner login is empty")
    short = head_sha[:MIN_PREFIX]
    for c in comments:
        if not isinstance(c, dict):
            raise ValueError(f"comment is not an object: {c!r}")
        if "editor" not in c or "via_app" not in c or not isinstance(c.get("editors"), list):
            raise ValueError("comment lacks editor or via_app (null when none) or editors (a list)")
        user, body = c.get("user"), c.get("body")
        # Logins compare case-insensitively on GitHub; the API returns the canonical spelling anyway.
        if not (isinstance(user, str) and isinstance(body, str) and user.lower() == owner.lower()):
            continue
        if c["via_app"] is not None:
            continue  # posted by an app with the owner's token, not typed by the owner
        # Anyone else in the edit history (a deleted account shows as null) may have written the sha.
        editors = list(c["editors"]) + ([] if c["editor"] is None else [c["editor"]])
        if any(not (isinstance(e, str) and e.lower() == owner.lower()) for e in editors):
            continue
        if names_sha(body, head_sha):
            return True, f"approved by {owner} for {short}"
    return False, f"waiting for {owner} to comment the head sha {short} on the PR"


def load(path: str) -> list[dict]:
    comments = []
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.strip():
                comments.append(json.loads(line))
    return comments


def main(argv: list[str]) -> int:
    if len(argv) != 4:
        print("usage: owner_approval.py <comments.jsonl> <head_sha> <owner_login>", file=sys.stderr)
        return 2
    try:
        ok, description = judge(load(argv[1]), argv[2], argv[3])
    except (OSError, ValueError) as e:  # json.JSONDecodeError is a ValueError
        print(f"bad input: {e}")
        return 2
    print(description)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
