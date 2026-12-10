# Distributed API Rate Limiter

Coding task: the rate-limiting layer of a public REST API that runs as several instances behind a load balancer.

Clients send `X-Api-Key`; each key gets its own sliding-window budget from its plan, enforced in Redis so all instances share it.

## Run

```bash
docker compose up --build
```

This starts **Redis**, **3 API instances** (`api`, `deploy.replicas: 3`) and an **nginx load balancer** on <http://localhost:8088> (change the port with `LB_PORT=9000 docker compose up`).

```bash
curl -i -H "X-Api-Key: free-key-1" http://localhost:8088/api/ping
scripts/ping.sh free-key-1 15     # sequential: status, X-Instance-Id, rate-limit headers
scripts/burst.sh free-key-1 50    # concurrent: counts status codes → 10 × 200, 40 × 429
scripts/burst.sh pro-key-1 150    # → 100 × 200, 50 × 429
# (exact while the whole burst fits in 1 s; a slower burst legitimately gets more 200s as the window slides)
```

`X-Instance-Id` shows which replica served each request, so you can see the balancer spread calls.

What you should see:

| Request | Response |
|---|---|
| no `X-Api-Key`, or a key not in the seed (keys are case-sensitive) | `401` |
| valid key, within budget | `200`, `X-RateLimit-Limit`, `X-RateLimit-Remaining` |
| valid key, over budget | `429`, `X-RateLimit-Limit`, `X-RateLimit-Remaining: 0`, `Retry-After` (seconds) |
| valid key, Redis unreachable | `503`, `Retry-After: 1` (fails closed) |

**One-command check.** `scripts/e2e.sh` starts its own copy of the stack (separate compose project, free port, so it
doesn't clash with the one above), checks every requirement of the task through the balancer, prints `PASS`/`FAIL`
per check and removes the stack again. Needs Docker, curl 7.66+ and perl. Under a minute once images are built;
exit code 0 only if all checks pass. The burst and sliding-window checks need their requests to land within one window; on a slow machine they are
retried, and fail rather than pass on a looser bound.

| Section | What it checks |
|---|---|
| /health and key lookup | `/health` needs no key; no key, an unknown key, a key in the wrong case → `401` |
| Headers, one budget across all instances, 429, honest Retry-After | 11 calls with one Free key spread over 3 instances: `X-RateLimit-Limit: 10` on each, `X-RateLimit-Remaining` 9 → 0, then `429` with `Retry-After: 1`; waiting that long → `200` |
| Plans under concurrent load | 50 concurrent Free calls → exactly 10 × `200`; 150 concurrent Pro → exactly 100; a second key on the same plan keeps its own budget; Pro headers `100`/`99` |
| Sliding window, not fixed | 10 calls at `…:ss.70`, one at the next second's `.15` → `429` (a fixed window would allow it) |
| The window is 1 second | 10 calls; 0.85 s later still `429`; 1.05 s after the last of them 10 × `200` again |
| Redis unreachable | `503` with `Retry-After: 1`, never an unlimited `200`; back to `200` once Redis returns |

`GET /health` is the container healthcheck; it is not rate limited and needs no key.

## How it works

**Sliding window log.** Each key has a Redis sorted set `rl:{key}` with one member per *allowed* request, scored by its time in microseconds. A request at time `now` is allowed when fewer than `limit` members fall in `(now − window, now]`. So the limit holds over every rolling window, not only clock-aligned ones: 10 requests at `…00.900` block the key until `…01.900`, though a new clock second starts at `…01.000`.

**Atomic and shared.** Trim, count, record and expire run in one Lua script (`RedisSlidingWindowRateLimiter`). Redis runs a script atomically, so concurrent requests from any instance are serialized and no race lets an extra one through. State lives only in Redis; the API instances are stateless.

**One clock.** The script reads the time from Redis `TIME`, not from the API host, so clock skew between instances cannot stretch or shrink the window. (Tests pass a fake clock instead.)

**Honest `Retry-After`.** Rejected requests are not recorded, so the next slot frees exactly when the oldest allowed request leaves the window: `oldest + window − now`. The header carries that, rounded **up** to whole seconds (at least 1), so a client that waits that long finds a free slot, unless other clients of the same key take it first.

**Memory.** Each set holds at most `limit` members and expires one window plus 1 s after its last allowed request.

## Seed data

From `src/RateLimiter.Api/appsettings.json` (section `RateLimiting`). Validated at startup.

| Plan | Limit | Window | Keys |
|---|---|---|---|
| Free | 10 | 1 s | `free-key-1`, `free-key-2` |
| Pro | 100 | 1 s | `pro-key-1`, `pro-key-2` |

Each key has its own budget; keys on the same plan do not share one.

## Develop and test

Needs the .NET 10 SDK (`global.json`) and Docker.

```bash
dotnet build RateLimiter.slnx
dotnet test RateLimiter.slnx                      # all tests; the integration tests start their own Redis (Testcontainers)
dotnet test tests/RateLimiter.Api.UnitTests       # unit tests only: no Docker, under a second
docker run -d --rm --name rl-redis -p 6379:6379 redis:7.4-alpine   # Redis for a local `dotnet run`
dotnet run --project src/RateLimiter.Api                         # http://localhost:5129
```

Warnings fail the build (`Directory.Build.props`). Package versions live in `Directory.Packages.props`.

`scripts/verify.sh` checks formatting (`dotnet format --verify-no-changes`, rules in `.editorconfig`) and runs what CI runs (build with `-warnaserror`, every test, a check that each test project passed at least one test, the gate script's tests) and then `scripts/e2e.sh`; `--fast` skips the e2e step.

VS Code: tasks `build`, `test`, `verify`, `e2e (docker compose)`, `test (unit, no Docker)`, `redis on :6379`, `compose up`/`down`. Launch config `RateLimiter.Api (local, needs Redis on :6379)`.

## CI and merging into main

CI runs only on the owner's self-hosted runners: label `[self-hosted, mbs-linux]`, served by the org's runner groups `mbs-private` and `tdl-private` (a new runner per job, Ubuntu 24.04, with Docker).

- **`ci`** (`.github/workflows/ci.yml`), on every PR into `main` and every push to `main`: restore, build (`-warnaserror`), `dotnet test` over the whole solution (unit and integration tests; the integration tests start Redis through Testcontainers; the job fails unless every test project in the solution ran and passed at least one test), and the gate script's own tests.
- **`owner-approval`** (`.github/workflows/owner-approval.yml`), on PR open/push/reopen/edit and on PR comments (created, edited, deleted): runs `main`'s copy of `ci.yml` on the PR's head commit, then posts the commit status `owner-approval` as the `distributed-rate-limiter-gate` GitHub App. It is **success** only when that CI passed **and** a PR comment by `aliaksei-smaliuk` names the head commit's sha. The comment must have been typed by the owner, not posted through an app with the owner's token, and nobody else may ever have edited it. The full sha or a prefix of at least 12 characters both count, and the sha has to stand as its own word. Git's usual 7 characters are not enough, because a commit matching 7 chosen hex digits can be generated in minutes.

**To merge a PR:** wait for `ci`, review, then comment the head sha, for example `reviewed 3f1c9e2a7b4d`. The full sha is on the PR's *Commits* tab, or comes from `gh pr view <n> --json headRefOid -q .headRefOid`. The gate re-runs: `owner-approval` turns *pending* as soon as a runner picks the run up (seconds to a minute), then takes a few minutes because it runs the tests again on that exact commit, and the PR becomes mergeable. Any new push changes the head sha, including *Update branch*, so it needs a new comment. Deleting or editing the approving comment re-judges the PR. A comment of yours that anyone else edited never counts, because write access lets people edit others' comments. Only conversation comments count; review comments don't.

**`main` is protected by the ruleset `main`** (Settings → Rules), with **no bypass**, not even for admins:

- every change goes through a PR, so there are no direct pushes, force pushes or deletion;
- required status checks are `ci` from GitHub Actions and `owner-approval` from the gate App;
- the branch must be up to date with `main` before merging.

A status with the same name from any other workflow or token doesn't satisfy the rule. The App's key is a secret of the environment `owner-approval-gate`, which only `main` may use. The gate's `pull_request_target`/`issue_comment` triggers always run `main`'s copy of the workflow, so a PR can't weaken the gate or the tests it runs. A PR's own workflow can ask for a token that edits comments, which is why a comment edited by anyone but the owner never counts. The repo's default workflow token is read-only as well.

What the gate cannot tell apart: a comment typed in the browser and one posted with the owner's own token (`gh`, a personal access token, an OAuth app). Anything holding such a token, a local coding agent included, can approve. Keep agents on a separate account or token if that matters.

## Layout

```
RateLimiter.slnx                      solution: src/, tests/, root build files
global.json                           pins the .NET SDK (10.0, latest feature band)
Directory.Build.props                 shared build settings: net10.0, nullable, analyzers, warnings as errors
Directory.Packages.props              every NuGet version (central package management)
nuget.config                          nuget.org only, so restores are reproducible
docker-compose.yml, Dockerfile        Redis + 3 API replicas + nginx; non-root runtime image
deploy/nginx/nginx.conf               round-robin across the api replicas
scripts/ping.sh, scripts/burst.sh     call the API through the balancer
scripts/e2e.sh                        the task's requirements end to end against docker compose
scripts/verify.sh                     local gate: build, all tests, gate script tests, e2e
CLAUDE.md, .claude/                   instructions for coding agents; hooks that format edited C#, apply its
                                      IDE suggestions at the end of a turn, and block
                                      gh commands that would approve or merge as the owner
.github/workflows/                    ci.yml (build + all tests), owner-approval.yml (merge gate)
.github/scripts/                      owner_approval.py (the gate's judge) and its tests

src/RateLimiter.Api/
  Program.cs                          composition only: services, pipeline, GET /api/ping, GET /health
  appsettings.json                    Redis connection + plans/keys seed
  Configuration/                      RateLimitOptions, PlanOptions (seed, typed), RateLimitOptionsValidator
  ApiKeys/                            IApiKeyStore, ConfigApiKeyStore (key → Plan), Plan, AddApiKeys()
  RateLimiting/                       IRateLimiter, RedisSlidingWindowRateLimiter (one atomic Lua script),
                                      RateLimitingMiddleware (401 / headers / 429 + Retry-After / 503),
                                      RateLimitDecision, AddRedisRateLimiting() / UseRateLimiting()
  Diagnostics/                        X-Instance-Id response header

tests/
  RateLimiter.Api.UnitTests/          no Docker: seed lookup, seed validation, Retry-After rounding
  RateLimiter.Api.IntegrationTests/   real Redis (Testcontainers), one or more in-process API instances
    Infrastructure/                   RedisFixture, RedisCollection, RedisTestBase, ApiFactory, Http helpers
    Requirements/                     one class per requirement: KeyLookup, ResponseHeader, Plan, SlidingWindow,
                                      Distribution, Ping (§1–§5), RetryAfter, Concurrency (correctness)
```

One API project is enough for a service this size: folders by feature, no separate domain or infrastructure
projects. The limiter sits behind `IRateLimiter`, so another store could replace Redis without touching the middleware.

---

## The task

### Context

You are building the rate-limiting layer of a public REST API. Clients authenticate with an `X-Api-Key` header, and each key belongs to a plan that defines how many requests it may make. The service runs as multiple instances (at least 3) behind a load balancer.

### Requirements

1. **Plans.** Each ApiKey has its own counter, and the limit comes from its plan (two keys on the same plan do not share a budget):
   - **Free:** 10 requests per second
   - **Pro:** 100 requests per second

   Keys and plans can be seeded from a config file or an in-memory store; no admin UI is needed.
2. **Algorithm.** Implement a Sliding Window. A naive Fixed Window is not acceptable: the limit must hold over any rolling period, not only over windows aligned to the clock.
3. **Distribution.** The limit for a key must be enforced consistently, no matter which instance serves a request.
4. **Response headers.** Every response to a request with a valid key carries `X-RateLimit-Limit` and `X-RateLimit-Remaining`. A `429 Too Many Requests` response also carries `Retry-After`.
5. **Endpoint and errors.** Expose one simple endpoint, `GET /api/ping` returning `200`. It serves as the example of how to utilize the load balancer: clients call it through the balancer. A missing or unknown key returns `401`.

### Correctness expectations

- The limiter stays correct under concurrent requests: no extra requests slip through a race.
- Retry-After is honest: a client that waits that long and retries should succeed.

### Out of scope

- **Authentication and key management:** Key lookup (a missing or unknown key returns `401`) is in scope; real authentication is not. Any key from your seed data counts as valid. No key issuance, rotation, expiry or secret storage.
- **Key and plan administration:** no admin API or UI, and no database for keys and plans. Plans stay fixed while the service runs.
- **Business logic:** the endpoint does no real work.
- **Other kinds of limiting:** no per-IP, per-endpoint or global limits.
- **Operations:** no metrics, tracing, dashboards, HTTPS/TLS, cloud deployment, Kubernetes or CI/CD.

### Deliverable

A link to a GitHub repository with your solution. We must be able to start and test it with `docker compose up`.
