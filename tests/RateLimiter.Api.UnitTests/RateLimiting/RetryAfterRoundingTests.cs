using RateLimiter.Api.RateLimiting;

namespace RateLimiter.Api.UnitTests.RateLimiting;

/// <summary>Retry-After carries whole seconds, rounded up, so waiting that long is always enough.</summary>
public sealed class RetryAfterRoundingTests
{
    [Fact]
    public void Retry_After_header_rounds_up_to_whole_seconds()
    {
        Assert.Equal(1, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.FromMicroseconds(1)));
        Assert.Equal(1, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.FromSeconds(1)));
        Assert.Equal(2, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.FromMilliseconds(1001)));
        Assert.Equal(1, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.Zero));
    }
}
