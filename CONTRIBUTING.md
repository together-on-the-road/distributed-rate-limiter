# CI and merging into main

This is for the repository's owner and contributors. Reviewing the take-home needs none of it: see
[README.md](README.md).

CI runs only on the owner's self-hosted runners: label `[self-hosted, mbs-linux]`, served by the org's runner groups
`mbs-private` and `tdl-private` (a new runner per job, Ubuntu 24.04, with Docker).

## Workflows

- **`ci`** (`.github/workflows/ci.yml`) runs on every PR into `main` and every push to `main`. It restores, builds
  with `-warnaserror`, runs `dotnet test` over the whole solution and the gate script's own tests. The integration
  tests start Redis through Testcontainers. The job fails unless every test project in the solution ran and passed
  at least one test.
- **`owner-approval`** (`.github/workflows/owner-approval.yml`) runs on every PR into `main` (open, push, reopen,
  edit) and on PR comments (created, edited, deleted). It runs `main`'s copy of `ci.yml` on the PR's head commit,
  then posts the commit status `owner-approval` as the `distributed-rate-limiter-gate` GitHub App.

`owner-approval` is **success** only when that CI passed **and** a PR comment by `aliaksei-smaliuk` names the head
commit's sha. For the comment to count:

- the owner typed it, rather than an app posting it with the owner's token;
- nobody else ever edited it;
- it is a conversation comment (review comments don't count);
- the gate can establish both of the above: a comment whose app origin can't be read, or whose edit history is too
  long to read in full, does not count;
- the sha stands as its own word, either in full or as a prefix of at least 12 characters. Git's usual 7 characters
  are not enough, because a commit matching 7 chosen hex digits can be generated in minutes.

The gate also fails when the PR's base is not `main`, when the PR's head or base changed while it ran, when a newer
event superseded the run, or when `main` has moved since the event that triggered the run. So re-running a gate
run from before `main` moved never passes: comment on the PR, or push, to start a fresh one. A run that does not
finish stays pending or posts failure.

## To merge a PR

1. Wait for `ci` and review the change.
2. Comment the head sha, for example `reviewed 3f1c9e2a7b4d`. The full sha is on the PR's *Commits* tab, or comes
   from `gh pr view <n> --json headRefOid -q .headRefOid`.
3. The gate re-runs. `owner-approval` turns *pending* as soon as a runner picks the run up (seconds to a minute).
   It then takes a few minutes, because it runs the tests again on that exact commit. After that the PR can be
   merged.

Any new push changes the head sha, including *Update branch*, so it needs a new comment. Deleting or editing the
approving comment re-judges the PR.

## Protection of `main`

`main` is protected by the ruleset `main` (Settings → Rules), with **no bypass**, not even for admins:

- every change goes through a PR, so there are no direct pushes, force pushes or deletion;
- the required status checks are `ci` from GitHub Actions and `owner-approval` from the gate App;
- the branch must be up to date with `main` before merging.

`owner-approval` is accepted only from the gate App, so no other workflow or token can satisfy it. `ci` is
accepted from any GitHub Actions workflow, including a PR's own copy of `ci.yml`; `owner-approval` is what
guarantees that `main`'s tests ran on the head commit. The App's key is a secret of
the environment `owner-approval-gate`, which only `main` may use. The gate's `pull_request_target` and
`issue_comment` triggers always run `main`'s copy of the workflow, so a PR can't weaken the gate or the tests it
runs. The repo's default workflow token is read-only. A PR's own workflow can still ask for a token that edits
comments, which is why a comment edited by anyone but the owner never counts.

What the gate cannot tell apart: a comment typed in the browser and one posted with the owner's own token (`gh`, a
personal access token, an OAuth app). Anything holding such a token can approve, a local coding agent included.
Keep agents on a separate account or token if that matters.
