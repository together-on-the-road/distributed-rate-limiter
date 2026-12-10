# Distributed API Rate Limiter

A take-home solution: the rate-limiting layer of a public REST API that runs as several instances behind a load
balancer. The task itself is quoted at the end, under [The task](#the-task).

Clients send `X-Api-Key`. Each key gets its own sliding-window budget from its plan, enforced in Redis so that all
instances share it.

## Run

```bash
docker compose up --build
```

This starts **Redis**, **3 API instances** (replicas of the compose service `api`) and an **nginx load balancer** on
<http://localhost:8088>. To check every requirement in one go instead, run `scripts/e2e.sh`
([below](#check-every-requirement-with-one-command)).

It needs only Docker with Compose v2 or later (`docker compose`, not the old `docker-compose`) and runs the same on
Linux, macOS and Windows, on x86-64 and arm64: everything is built and run in Linux containers, and no host file is
mounted into them. On Windows, Docker Desktop must be in its default Linux-containers mode.

For another port: `LB_PORT=18088 docker compose up --build`, or in PowerShell
`$env:LB_PORT=18088; docker compose up --build` (the variable stays set for that session). Then use that port in the
URLs below too. In Windows PowerShell 5.1 `curl` is an alias, so call `curl.exe`; the `scripts/` are bash, so on
Windows run them from Git Bash or WSL.

Plans and keys are seeded from `src/RateLimiter.Api/appsettings.json` (section `RateLimiting`) and validated at
startup: at least one plan and one key, every limit at least 1, every window 1–3600 s (default 1), every key on an
existing plan.

| Plan | Limit | Window | Keys |
|---|---|---|---|
| Free | 10 | 1 s | `free-key-1`, `free-key-2` |
| Pro | 100 | 1 s | `pro-key-1`, `pro-key-2` |

Each key has its own budget: keys on the same plan do not share one.

```bash
curl -i -H "X-Api-Key: free-key-1" http://localhost:8088/api/ping
scripts/ping.sh free-key-1 15    # one call at a time: status, X-Instance-Id, rate-limit headers
scripts/burst.sh free-key-1 50   # all at once, counts status codes: 10 × 200, 40 × 429
scripts/burst.sh pro-key-1 150   # 100 × 200, 50 × 429
```

`X-Instance-Id` names the instance that served the call, so `ping.sh` shows the balancer spreading the calls. The
burst counts are exact while the whole burst lands within 1 s; a slower burst legitimately gets more `200`s as the
window slides. Both scripts take the base URL as a third argument (default `http://localhost:8088`).

Every request under `/api/` goes through the limiter; `/api/ping` is the only endpoint there. What you should see:

| Request | Response |
|---|---|
| `GET /health` | `200`; no key needed, not rate limited (it is the container healthcheck) |
| no `X-Api-Key`, or a key not in the seed (keys are case-sensitive) | `401`, no rate-limit headers, no budget spent |
| valid key, within budget | `200` (other `/api/` requests get their own status, e.g. `404`), `X-RateLimit-Limit`, `X-RateLimit-Remaining` |
| valid key, over budget | `429`, `X-RateLimit-Limit`, `X-RateLimit-Remaining: 0`, `Retry-After` (seconds) |
| valid key, Redis unreachable or failing | `503` (if Redis is unreachable, after the client's ~5 s timeout), `X-RateLimit-Limit`, `X-RateLimit-Remaining: 0`, `Retry-After: 1` |

Bodies are small JSON: `{"status":"pong","instance":…}` for `/api/ping`, and `{"error":…}` for `401`, `429` (plus
`retryAfterSeconds`) and `503`.

## Check every requirement with one command

`scripts/e2e.sh` starts its own copy of the stack: a separate compose project on a free port, so it does not clash
with the one above. It checks every requirement of the task through the balancer, prints `PASS` or `FAIL` per check
and removes the stack again. It needs Docker with Compose v2, curl 7.68+ and perl, and takes under a minute once the images are
built. The exit code is 0 only if every check passes.

The burst and sliding-window checks need their requests to land within one window. On a busy machine they are
retried; if the timing still misses, they fail rather than pass on a looser bound.

It prints these sections, with the task's requirement numbers in parentheses:

- **`/health` and key lookup (§5)**: `/health` needs no key; no key, an unknown key, a key in the wrong case →
  `401`. (`/api/ping` → `200` is checked in the next section.)
- **Headers, one budget across all instances, `429`, honest `Retry-After` (§3, §4)**: 11 calls with one Free key,
  served by all 3 instances: `200` with `X-RateLimit-Limit: 10` and `X-RateLimit-Remaining` 9 → 0, then `429` with
  `Retry-After: 1`. Waiting that long → `200` again (the correctness expectation on `Retry-After`).
- **Plans under concurrent load: nothing slips through a race (§1, correctness)**: 50 concurrent Free calls →
  exactly 10 × `200`, and 150 concurrent Pro calls → exactly 100; right after each burst, `429` with
  `X-RateLimit-Remaining: 0` and `Retry-After: 1`. A second Free key still gets `200` (its own budget), and a second
  Pro key gets `X-RateLimit-Limit: 100`, `X-RateLimit-Remaining: 99`.
- **Sliding window, not fixed: a new clock second does not reset the budget (§2)**: 10 calls at `hh:mm:ss.700`,
  then one at `.150` of the next second → `429`. A fixed window would allow it.
- **The window is 1 second: not shorter, not longer (§1)**: 10 calls, then an 11th 0.85 s after the first of them
  → still `429`; 1.05 s after the last of the 10, another 10 calls → all `200`.
- **Redis unreachable: fail closed (design choice, not a task requirement)**: `503` with
  `X-RateLimit-Limit`, `X-RateLimit-Remaining: 0` and `Retry-After: 1`, never an unlimited `200`; `200` again once
  Redis is back.

## How it works

**Sliding window log.** Each key has a Redis sorted set `rl:{key}` with one member per *allowed* request, scored by
its time in microseconds. A request at time `now` is allowed when fewer than `limit` members fall in
`(now − window, now]`. So the limit holds over every rolling window, not only clock-aligned ones: 10 requests at
`12:00:00.900` block the key until `12:00:01.900`, although a new clock second starts at `12:00:01.000`.

**Atomic and shared.** Trim, count, record and expire run in one Lua script (`RedisSlidingWindowRateLimiter`). Redis
runs a script atomically, so concurrent requests from any instance are serialized and no race lets an extra one
through. State lives only in Redis; the API instances are stateless.

**One clock.** The script reads the time from Redis `TIME`, not from the API host, so clock skew between instances
cannot stretch or shrink the window. (Most tests pass a fake clock instead.)

**Honest `Retry-After`.** Rejected requests are not recorded, so the next slot frees exactly when the oldest allowed
request leaves the window: `oldest + window − now`. The header carries that, rounded **up** to whole seconds (at
least 1), so a client that waits that long finds a free slot, unless other clients of the same key take it first.
With the seed's 1 s windows the header is therefore always `1`; the unit tests cover the rounding of longer waits.
To see a longer one, set a plan's `WindowSeconds` to 5 in `appsettings.json` and rebuild.

**Fails closed.** If Redis cannot be reached or fails, the request gets `503`, never an unchecked `200`.

**Memory.** Each set holds at most `limit` members and expires one window plus 1 s after its last allowed request.

## Develop and test

Needs the .NET 10 SDK (`global.json`) and Docker; `scripts/verify.sh` also needs python3, jq, curl 7.68+ and perl.

```bash
dotnet build RateLimiter.slnx
dotnet test RateLimiter.slnx                 # all tests; integration tests start Redis themselves
dotnet test tests/RateLimiter.Api.UnitTests  # unit tests only: no Docker; they run in under 1 s

# Run locally, outside compose: Redis on :6379, then the API on http://localhost:5129
docker run -d --rm --name rl-redis -p 6379:6379 redis:7.4-alpine
dotnet run --project src/RateLimiter.Api
```

Warnings fail the build (`Directory.Build.props`). Package versions live in `Directory.Packages.props`, code style
in `.editorconfig`.

`scripts/verify.sh` runs every local check: formatting (`dotnet format --verify-no-changes`), a build with
`-warnaserror`, every test, a check that each test project passed at least one test, the tests of the merge-gate
script (see [Repository tooling](#repository-tooling-not-part-of-the-solution)), and finally `scripts/e2e.sh`.
`--fast` skips the e2e step.

## Layout

One API project is enough for a service this size: folders by feature, no separate domain or infrastructure
projects. The limiter sits behind `IRateLimiter`, so another store could replace Redis without touching the
middleware.

```text
RateLimiter.slnx                    solution: src/, tests/, root build files
global.json                         pins the .NET SDK (10.0, latest feature band)
Directory.Build.props               net10.0, nullable, analyzers, warnings as errors
Directory.Packages.props            every NuGet version (central package management)
nuget.config                        nuget.org only, so restores are reproducible
.editorconfig                       code style; tests/.editorconfig relaxes a few rules for tests
docker-compose.yml, Dockerfile      Redis + 3 API instances + nginx; non-root runtime image
deploy/nginx/                       nginx.conf (round-robin across the API instances), baked into the lb image
scripts/ping.sh, scripts/burst.sh   call the API through the balancer
scripts/e2e.sh                      the task's requirements end to end against docker compose
scripts/verify.sh                   every local check: format, build, tests, gate-script tests, e2e
.gitattributes, .gitignore          line endings (LF for scripts), files git ignores
.dockerignore                       keeps build output, tests and scripts out of the image build

src/RateLimiter.Api/
  Program.cs                        services, pipeline, GET /api/ping, GET /health
  appsettings.json                  Redis connection + plans/keys seed
  Properties/launchSettings.json    local dotnet run on http://localhost:5129
  Configuration/                    RateLimitOptions, PlanOptions, RateLimitOptionsValidator
  ApiKeys/                          IApiKeyStore, ConfigApiKeyStore (key → Plan), Plan, AddApiKeys()
  RateLimiting/                     IRateLimiter, RedisSlidingWindowRateLimiter (one Lua script),
                                    RateLimitingMiddleware (401, headers, 429, 503),
                                    RateLimitDecision, registration extensions
  Diagnostics/                      X-Instance-Id response header

tests/
  RateLimiter.Api.UnitTests/        no Docker: seed lookup, seed validation, Retry-After rounding
  RateLimiter.Api.IntegrationTests/ real Redis (Testcontainers), in-process instances
    Infrastructure/                 Redis fixture and collection, test base, ApiFactory, Http
    Requirements/                   per requirement: Plan §1, SlidingWindow §2, Distribution §3,
                                    ResponseHeader §4, KeyLookup and Ping §5; RetryAfter and
                                    Concurrency (correctness expectations)
```

## Repository tooling (not part of the solution)

The task leaves CI/CD out of scope; these files only maintain the repository.

- **CI and merging.** `.github/workflows/ci.yml` builds and runs every test on each PR into `main` and each push to
  it. `main` takes changes only through a PR that passed `ci` and the owner's approval gate
  (`.github/workflows/owner-approval.yml`). `.github/scripts/` holds the gate's judge `owner_approval.py`, the
  `join_comments.jq` that prepares its input, and their tests. Details: [CONTRIBUTING.md](CONTRIBUTING.md).
- **VS Code.** `.vscode/` holds editor settings, recommended extensions, tasks (`build`, `test`, `verify`,
  `e2e (docker compose)`, `test (unit, no Docker)`, `redis on :6379`, `compose up`/`down`) and the launch config
  `RateLimiter.Api (local, needs Redis on :6379)`.
- **Coding agents.** `CLAUDE.md` holds instructions for them. `.claude/settings.json` holds their permission
  allowlist and hooks (`.claude/hooks/`) that format edited C#, apply IDE suggestions at the end of a turn, and
  block `gh` commands that would approve or merge as the owner.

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
