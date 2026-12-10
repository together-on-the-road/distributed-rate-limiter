using System.Globalization;
using RateLimiter.Api.ApiKeys;
using StackExchange.Redis;

namespace RateLimiter.Api.RateLimiting;

/// <summary>
/// Sliding-window-log limiter backed by Redis, shared by every API instance.
/// </summary>
/// <remarks>
/// <para>
/// Each key has a sorted set <c>rl:{apiKey}</c> holding one member per <b>allowed</b> request, scored by its time in
/// microseconds. A request at time <c>now</c> is allowed when fewer than <c>limit</c> members lie in
/// <c>(now − window, now]</c>, so the limit holds over every rolling window, not only clock-aligned ones.
/// </para>
/// <para>
/// The whole check-and-record runs as one Lua script, which Redis executes atomically: concurrent requests from any
/// number of instances are serialized by Redis, so no race lets an extra request through.
/// </para>
/// <para>
/// Clock: by default the script reads Redis <c>TIME</c>, so every instance uses one clock and skew between API hosts
/// cannot widen or shrink the window. A non-system <see cref="TimeProvider"/> (tests) supplies the time instead.
/// </para>
/// <para>
/// Retry-After: rejected requests are not recorded, so the next slot frees exactly when the oldest allowed request
/// leaves the window, at <c>oldest + window</c>. The wait is rounded up to whole seconds for the header, so a client
/// that waits that long finds a free slot (unless other clients of the same key take it first).
/// </para>
/// </remarks>
public sealed class RedisSlidingWindowRateLimiter(IConnectionMultiplexer redis, TimeProvider time) : IRateLimiter
{
    private const string KeyPrefix = "rl:";

    // KEYS[1] = per-key sorted set
    // ARGV[1] = limit, ARGV[2] = window (µs), ARGV[3] = now (µs) or "" to use Redis TIME, ARGV[4] = unique member
    // Returns { allowed (1/0), remaining, retryAfterMicros }.
    private const string Script =
        """
        local key = KEYS[1]
        local limit = tonumber(ARGV[1])
        local window = tonumber(ARGV[2])
        local now = tonumber(ARGV[3])
        if not now then
            local t = redis.call('TIME')
            now = tonumber(t[1]) * 1000000 + tonumber(t[2])
        end

        -- Drop requests that have left the rolling window (now - window, now].
        redis.call('ZREMRANGEBYSCORE', key, '-inf', now - window)
        local count = redis.call('ZCARD', key)

        if count < limit then
            redis.call('ZADD', key, now, ARGV[4])
            redis.call('PEXPIRE', key, math.ceil(window / 1000) + 1000)
            return { 1, limit - count - 1, 0 }
        end

        local oldest = tonumber(redis.call('ZRANGE', key, 0, 0, 'WITHSCORES')[2])
        local wait = oldest + window - now
        if wait < 1 then wait = 1 end
        return { 0, 0, wait }
        """;

    private readonly bool _useRedisClock = ReferenceEquals(time, TimeProvider.System);

    public async Task<RateLimitDecision> AcquireAsync(string apiKey, Plan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        ArgumentNullException.ThrowIfNull(plan);
        cancellationToken.ThrowIfCancellationRequested();

        var windowMicros = (long)plan.Window.TotalMicroseconds;
        var now = _useRedisClock
            ? string.Empty
            : ((time.GetUtcNow() - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond)
                .ToString(CultureInfo.InvariantCulture);

        // StackExchange.Redis sends EVALSHA once the script is cached on the server, EVAL otherwise.
        var result = (RedisResult[])(await redis.GetDatabase().ScriptEvaluateAsync(
            Script,
            [(RedisKey)(KeyPrefix + apiKey)],
            [plan.Limit, windowMicros, now, Guid.NewGuid().ToString("N")]))!;

        var allowed = (long)result[0] == 1;
        var remaining = (int)(long)result[1];
        if (allowed)
            return new RateLimitDecision(true, plan.Limit, remaining, null);

        var retryAfter = TimeSpan.FromMicroseconds((long)result[2]);
        return new RateLimitDecision(false, plan.Limit, 0, retryAfter);
    }
}
