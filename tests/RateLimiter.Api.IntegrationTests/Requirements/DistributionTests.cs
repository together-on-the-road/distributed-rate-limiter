using System.Net;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.IntegrationTests.Infrastructure;
using RateLimiter.Api.RateLimiting;
using static RateLimiter.Api.IntegrationTests.Infrastructure.Http;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>§3: the limit for a key is enforced consistently, whichever instance serves the request.</summary>
[Collection(RedisCollection.Name)]
public sealed class DistributionTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Limit_is_shared_across_instances()
    {
        var clock = new FakeTimeProvider(Start);
        await using var a = new ApiFactory(Redis.ConnectionString, clock);
        await using var b = new ApiFactory(Redis.ConnectionString, clock);
        await using var c = new ApiFactory(Redis.ConnectionString, clock);
        var clients = new[] { a.ClientFor("free-key-1"), b.ClientFor("free-key-1"), c.ClientFor("free-key-1") };

        // Round-robin, like the balancer: each instance alone would allow 10, together they allow 10.
        var responses = new List<HttpResponseMessage>();
        for (var i = 0; i < 15; i++) responses.Add(await clients[i % 3].GetAsync("/api/ping"));

        Assert.All(responses.Take(10), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.All(responses.Skip(10), r => Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode));
        Assert.Equal(
            Enumerable.Range(0, 10).Select(i => (9 - i).ToString()),
            responses.Take(10).Select(r => Header(r, RateLimitingMiddleware.RemainingHeader)));
    }
}
