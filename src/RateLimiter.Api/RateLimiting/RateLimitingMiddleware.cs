using System.Globalization;
using RateLimiter.Api.ApiKeys;
using StackExchange.Redis;

namespace RateLimiter.Api.RateLimiting;

/// <summary>
/// Per-request pipeline step: key lookup → rate-limit check → headers.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Missing or unknown <c>X-Api-Key</c> → <c>401</c>; no budget is spent.</item>
/// <item>Valid key → <c>X-RateLimit-Limit</c> and <c>X-RateLimit-Remaining</c> on the response, whatever its status.</item>
/// <item>Over the limit → <c>429</c> with <c>Retry-After</c> in whole seconds, rounded up.</item>
/// <item>Redis unreachable → <c>503</c> with <c>Retry-After: 1</c> (fail closed: the limit is never silently lifted).</item>
/// </list>
/// </remarks>
public sealed partial class RateLimitingMiddleware(
    RequestDelegate next,
    IApiKeyStore keys,
    IRateLimiter limiter,
    ILogger<RateLimitingMiddleware> logger)
{
    public const string ApiKeyHeader = "X-Api-Key";
    public const string LimitHeader = "X-RateLimit-Limit";
    public const string RemainingHeader = "X-RateLimit-Remaining";
    public const string RetryAfterHeader = "Retry-After";

    public async Task InvokeAsync(HttpContext context)
    {
        var apiKey = context.Request.Headers[ApiKeyHeader].ToString();
        if (string.IsNullOrEmpty(apiKey) || !keys.TryGetPlan(apiKey, out var plan))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(
                new { error = $"Missing or unknown {ApiKeyHeader}." }, context.RequestAborted);
            return;
        }

        RateLimitDecision decision;
        try
        {
            decision = await limiter.AcquireAsync(apiKey, plan, context.RequestAborted);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            LogStoreUnavailable(logger, ex);
            SetHeaders(context.Response, plan.Limit, 0);
            context.Response.Headers[RetryAfterHeader] = "1";
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(
                new { error = "Rate-limit store unavailable." }, context.RequestAborted);
            return;
        }

        SetHeaders(context.Response, decision.Limit, decision.Remaining);

        if (!decision.Allowed)
        {
            var seconds = ToRetryAfterSeconds(decision.RetryAfter);
            context.Response.Headers[RetryAfterHeader] = seconds.ToString(CultureInfo.InvariantCulture);
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            await context.Response.WriteAsJsonAsync(
                new { error = "Too many requests.", retryAfterSeconds = seconds }, context.RequestAborted);
            return;
        }

        await next(context);
    }

    /// <summary>Retry-After takes whole seconds; round up so waiting that long is always enough.</summary>
    public static long ToRetryAfterSeconds(TimeSpan? retryAfter) =>
        Math.Max(1, (long)Math.Ceiling((retryAfter ?? TimeSpan.Zero).TotalSeconds));

    [LoggerMessage(Level = LogLevel.Error, Message = "Rate-limit store unavailable; rejecting request (fail closed).")]
    private static partial void LogStoreUnavailable(ILogger logger, Exception exception);

    private static void SetHeaders(HttpResponse response, int limit, int remaining)
    {
        response.Headers[LimitHeader] = limit.ToString(CultureInfo.InvariantCulture);
        response.Headers[RemainingHeader] = remaining.ToString(CultureInfo.InvariantCulture);
    }
}
