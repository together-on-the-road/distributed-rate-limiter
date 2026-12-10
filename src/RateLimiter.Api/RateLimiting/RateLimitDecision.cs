namespace RateLimiter.Api.RateLimiting;

/// <summary>
/// Outcome of one rate-limit check. Feeds the response headers:
/// X-RateLimit-Limit ← <see cref="Limit"/>, X-RateLimit-Remaining ← <see cref="Remaining"/>,
/// Retry-After ← <see cref="RetryAfter"/> (only when <see cref="Allowed"/> is false).
/// </summary>
public sealed record RateLimitDecision(bool Allowed, int Limit, int Remaining, TimeSpan? RetryAfter);
