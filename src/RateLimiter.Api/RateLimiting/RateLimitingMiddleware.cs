using RateLimiter.Api.ApiKeys;

namespace RateLimiter.Api.RateLimiting;

/// <summary>
/// Per-request pipeline step: key lookup → rate-limit check → headers.
/// Currently a pass-through so the skeleton runs end to end.
/// </summary>
public sealed class RateLimitingMiddleware(RequestDelegate next, IApiKeyStore keys, IRateLimiter limiter)
{
    public const string ApiKeyHeader = "X-Api-Key";

    public async Task InvokeAsync(HttpContext context)
    {
        // TODO(task §5): missing or unknown X-Api-Key → 401 (use `keys.TryGetPlan`).
        // TODO(task §1–3): `await limiter.AcquireAsync(apiKey, plan, context.RequestAborted)`.
        // TODO(task §4): on every response for a valid key set X-RateLimit-Limit and X-RateLimit-Remaining;
        //                when not allowed return 429 Too Many Requests with Retry-After.
        _ = keys;
        _ = limiter;
        await next(context);
    }
}
