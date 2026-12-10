using System.Net;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.IntegrationTests.Infrastructure;
using RateLimiter.Api.RateLimiting;
using static RateLimiter.Api.IntegrationTests.Infrastructure.Http;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>§1: each key gets its own budget, sized by its plan.</summary>
[Collection(RedisCollection.Name)]
public sealed class PlanTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Free_key_gets_429_on_the_11th_request_within_a_second()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(Redis.ConnectionString, clock);
        var client = api.ClientFor("free-key-1");

        var first = await SendAsync(client, 10, () => clock.Advance(TimeSpan.FromMilliseconds(90)));
        var eleventh = await client.GetAsync("/api/ping");   // at +900 ms

        Assert.All(first, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
    }

    [Fact]
    public async Task Pro_key_gets_429_on_the_101st_request_within_a_second()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(Redis.ConnectionString, clock);
        var client = api.ClientFor("pro-key-1");

        var first = await SendAsync(client, 100, () => clock.Advance(TimeSpan.FromMilliseconds(9)));
        var hundredFirst = await client.GetAsync("/api/ping");   // at +900 ms

        Assert.All(first, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal("100", Header(first[0], RateLimitingMiddleware.LimitHeader));
        Assert.Equal(HttpStatusCode.TooManyRequests, hundredFirst.StatusCode);
    }

    [Fact]
    public async Task Two_keys_on_the_same_plan_do_not_share_a_budget()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(Redis.ConnectionString, clock);

        var key1 = await SendAsync(api.ClientFor("free-key-1"), 11);
        var key2 = await SendAsync(api.ClientFor("free-key-2"), 11);
        var pro1 = await SendAsync(api.ClientFor("pro-key-1"), 101);
        var pro2 = await SendAsync(api.ClientFor("pro-key-2"), 101);

        foreach (var (batch, limit) in new[] { (key1, 10), (key2, 10), (pro1, 100), (pro2, 100) })
        {
            Assert.Equal(limit, batch.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(HttpStatusCode.TooManyRequests, batch[^1].StatusCode);
        }
    }
}
