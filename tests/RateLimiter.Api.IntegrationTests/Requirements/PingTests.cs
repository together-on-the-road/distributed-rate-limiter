using System.Net;
using RateLimiter.Api.Diagnostics;
using RateLimiter.Api.IntegrationTests.Infrastructure;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>§5: the one endpoint, GET /api/ping, and the unlimited health check.</summary>
[Collection(RedisCollection.Name)]
public sealed class PingTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Ping_returns_200()
    {
        await using var api = new ApiFactory(Redis.ConnectionString);
        var client = api.ClientFor("free-key-1");

        var response = await client.GetAsync("/api/ping");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains(InstanceIdExtensions.InstanceIdHeader));
    }

    [Fact]
    public async Task Health_is_not_rate_limited_and_needs_no_key()
    {
        await using var api = new ApiFactory(Redis.ConnectionString);
        var client = api.ClientFor(null);

        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }
}
