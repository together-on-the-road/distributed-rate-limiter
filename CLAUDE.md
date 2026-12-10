# distributed-rate-limiter

A take-home coding task: the rate-limiting layer of a REST API (.NET 10, Redis sliding window, 3 replicas behind
nginx). The task text, the design and the layout are in `README.md`; read it first.

## Keep it a take-home

- Solve the task as written in README "The task", nothing more. Its "Out of scope" list is binding: no auth or key
  management, admin API, metrics, tracing, TLS, Kubernetes, other kinds of limits.
- Prefer the smallest change that a reviewer can read in one sitting. No new projects, layers or packages unless
  the task needs them.
- Keep README accurate whenever behaviour, commands or layout change.

## Commands

```bash
scripts/verify.sh           # the gate: formatting, build -warnaserror, all tests, gate script tests, then e2e
scripts/verify.sh --fast    # the same without e2e (no compose stack)
scripts/e2e.sh              # the task's requirements against docker compose, through the balancer (under a minute once images are built)
dotnet test tests/RateLimiter.Api.UnitTests    # unit tests only, no Docker
dotnet format RateLimiter.slnx                 # format all C# by .editorconfig
```

Tools: .NET 10 SDK, Docker, python3, jq, curl 7.68+, perl. Integration tests start Redis through Testcontainers; e2e
starts its own compose project on a free port and removes it. Both need Docker running.

`.claude/hooks/format.sh` formats every `.cs` file you edit (whitespace, by `.editorconfig`); verify checks
the rest (style, using order). At the end of each turn `.claude/hooks/cleanup.sh` applies the IDE suggestions
(unnecessary usings and the like) to the `.cs` files changed since HEAD. Keep `.editorconfig` as the one source of style.

## Done means

`scripts/verify.sh` exits 0. Report its result honestly; never weaken, skip or delete a test or check to get
there. A new requirement or bug fix gets a test in `tests/RateLimiter.Api.IntegrationTests/Requirements/` (or the
unit tests if it needs no Redis).

## Merging into main: never for the owner

`main` takes changes only through a PR that has `ci` and `owner-approval`. The owner approves by commenting the head
sha on the PR, and `gh` here is logged in as the owner, so a comment from you counts as theirs. Never comment on,
review, approve or merge a PR. `.claude/hooks/no-owner-approval.sh` blocks the usual `gh` forms, but it is only a
regex over the command line: the rule applies whether or not it fires.

Commit or push only when asked. Once a branch is pushed, wait for `ci`, then ask the owner to review and merge.
Don't edit `.github/` (CI and the gate) unless the task is about them.
