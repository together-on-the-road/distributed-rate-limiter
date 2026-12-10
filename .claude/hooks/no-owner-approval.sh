#!/usr/bin/env bash
# PreToolUse hook (Bash). gh here is logged in as the repo owner, so a PR comment naming the head sha posted by an
# agent would count as the owner's approval in the merge gate (README, "CI and merging into main"). Block merging,
# approving and commenting on PRs; the owner does those. Exit 2 = block, with the reason on stderr.
# Best effort: a regex over the command line, so it errs towards blocking and can't see through shell variables.
cmd=$(python3 -c 'import json, sys; print(json.load(sys.stdin).get("tool_input", {}).get("command", ""))' 2>/dev/null) || exit 0

block() { echo "Blocked by .claude/hooks/no-owner-approval.sh: $1. The owner reviews, approves and merges; ask them." >&2; exit 2; }
has() { printf '%s' "$cmd" | grep -Eq "$1"; }
hasi() { printf '%s' "$cmd" | grep -Eiq "$1"; }

# `gh`, then any global flags (-R owner/repo, --repo=...), then the subcommand, which ends at anything but a name char.
gh='(^|[^[:alnum:]_.-])gh([[:space:]]+-[^[:space:]]*([[:space:]]+[^-[:space:]][^[:space:]]*)?)*[[:space:]]+'
end='([^[:alnum:]_-]|$)'
has "${gh}pr[[:space:]]+(merge|comment|review)${end}" && block "gh pr merge/comment/review"
has '(^|[^[:alnum:]_-])xargs[^|;&]*[[:space:]]gh([[:space:]]|$)' && block "gh run through xargs (can't see its arguments)"
has "${gh}alias[[:space:]]+set${end}" && block "gh alias set (an alias could hide pr merge/comment)"
has "${gh}issue[[:space:]]+comment${end}" && block "gh issue comment (a PR's conversation comments are issue comments)"
if has "${gh}api${end}"; then
  # REST: a write method, or fields without an explicit GET (fields make gh POST), aimed at comments, reviews or merges.
  if has '/(comments|reviews|merge)'; then
    hasi "(-X|--method)[[:space:]=]*[\"']?(POST|PATCH|PUT)" && block "gh api write to PR comments/reviews/merge"
    hasi "(-X|--method)[[:space:]=]*[\"']?GET" ||
      { has '[[:space:]](-f|-F|--field|--raw-field|--input)' && block "gh api write to PR comments/reviews/merge"; }
  fi
  # GraphQL: a mutation that comments, reviews or merges, or a query this hook can't read (from a file or a substitution).
  has 'addComment|updateIssueComment|addPullRequestReview|updatePullRequestReview|submitPullRequestReview|mergePullRequest|enablePullRequestAutoMerge' &&
    block "gh api graphql mutation that comments, reviews or merges"
  has 'graphql' && has 'query=@|--input|\$\(|`' && block "gh api graphql with a query this hook can't inspect"
fi
exit 0
