using System.Net;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.IntegrationTests.Infrastructure;
using RateLimiter.Api.RateLimiting;
using static RateLimiter.Api.IntegrationTests.Infrastructure.Http;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>§4: every response to a valid key carries the rate-limit headers, the 429 included.</summary>
[Collection(RedisCollection.Name)]
public sealed class ResponseHeaderTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Valid_key_response_has_limit_and_remaining_headers()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(Redis.ConnectionString, clock);

        var responses = await SendAsync(api.ClientFor("free-key-1"), 11);

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, responses[i].StatusCode);
            Assert.Equal("10", Header(responses[i], RateLimitingMiddleware.LimitHeader));
            Assert.Equal((9 - i).ToString(), Header(responses[i], RateLimitingMiddleware.RemainingHeader));
            Assert.False(responses[i].Headers.Contains(RateLimitingMiddleware.RetryAfterHeader));
        }

        // The 429 carries them too.
        Assert.Equal(HttpStatusCode.TooManyRequests, responses[10].StatusCode);
        Assert.Equal("10", Header(responses[10], RateLimitingMiddleware.LimitHeader));
        Assert.Equal("0", Header(responses[10], RateLimitingMiddleware.RemainingHeader));
        Assert.NotNull(Header(responses[10], RateLimitingMiddleware.RetryAfterHeader));
    }
}
