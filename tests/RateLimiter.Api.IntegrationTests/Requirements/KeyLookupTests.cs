using System.Net;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.IntegrationTests.Infrastructure;
using RateLimiter.Api.RateLimiting;
using static RateLimiter.Api.IntegrationTests.Infrastructure.Http;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>§5: a missing or unknown key returns 401 and spends no budget.</summary>
[Collection(RedisCollection.Name)]
public sealed class KeyLookupTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Missing_key_returns_401()
    {
        await using var api = new ApiFactory(Redis.ConnectionString);

        var response = await api.ClientFor(null).GetAsync("/api/ping");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains(RateLimitingMiddleware.LimitHeader));
    }

    [Theory]
    [InlineData("no-such-key")]
    [InlineData("FREE-KEY-1")]   // keys are case-sensitive
    [InlineData(" free-key-1x")]
    public async Task Unknown_key_returns_401(string key)
    {
        await using var api = new ApiFactory(Redis.ConnectionString);

        var response = await api.ClientFor(key).GetAsync("/api/ping");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains(RateLimitingMiddleware.LimitHeader));
    }

    [Fact]
    public async Task Rejected_401_requests_do_not_spend_any_budget()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(Redis.ConnectionString, clock);
        for (var i = 0; i < 20; i++) await api.ClientFor("nope").GetAsync("/api/ping");

        var codes = await SendAsync(api.ClientFor("free-key-1"), 10);

        Assert.All(codes, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
    }
}
