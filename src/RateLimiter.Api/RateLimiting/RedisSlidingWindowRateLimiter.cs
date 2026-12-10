using RateLimiter.Api.ApiKeys;
using StackExchange.Redis;

namespace RateLimiter.Api.RateLimiting;

/// <summary>
/// Sliding-window limiter backed by Redis, shared by every API instance.
/// </summary>
public sealed class RedisSlidingWindowRateLimiter(IConnectionMultiplexer redis, TimeProvider time) : IRateLimiter
{
    public Task<RateLimitDecision> AcquireAsync(string apiKey, Plan plan, CancellationToken cancellationToken = default)
    {
        // TODO(task §2, §3, correctness): implement the sliding window.
        //  - Not a fixed window: the limit must hold over ANY rolling period of plan.Window.
        //  - State in Redis, so every instance sees the same counter for a key.
        //  - Check-and-record must be atomic (no race lets an extra request through).
        //  - Retry-After must be honest: waiting that long and retrying must succeed.
        _ = redis;
        _ = time;
        throw new NotImplementedException("Sliding window rate limiter is not implemented yet.");
    }
}
