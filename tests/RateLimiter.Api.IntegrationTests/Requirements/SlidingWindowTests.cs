using System.Net;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.IntegrationTests.Infrastructure;
using static RateLimiter.Api.IntegrationTests.Infrastructure.Http;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>§2: the limit holds over every rolling window, not only clock-aligned ones (no fixed window).</summary>
[Collection(RedisCollection.Name)]
public sealed class SlidingWindowTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Limit_holds_over_a_rolling_window_not_aligned_to_the_clock()
    {
        var clock = new FakeTimeProvider(Start);           // xx:xx:00.500
        await using var api = new ApiFactory(Redis.ConnectionString, clock);
        var client = api.ClientFor("free-key-1");

        clock.Advance(TimeSpan.FromMilliseconds(400));     // 00.900: 10 requests just before a second boundary
        Assert.All(await SendAsync(client, 10), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        clock.Advance(TimeSpan.FromMilliseconds(200));     // 01.100: new clock second, but the same rolling second
        var afterBoundary = await client.GetAsync("/api/ping");
        Assert.Equal(HttpStatusCode.TooManyRequests, afterBoundary.StatusCode);   // a fixed window would allow 10 more

        clock.Advance(TimeSpan.FromMilliseconds(799));     // 01.899: 999 ms after the burst, still inside its window
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/ping")).StatusCode);

        clock.Advance(TimeSpan.FromMilliseconds(1));       // 01.900: the burst leaves the window
        Assert.All(await SendAsync(client, 10), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
    }

    [Fact]
    public async Task Requests_leave_the_window_one_by_one_as_it_slides()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(Redis.ConnectionString, clock);
        var client = api.ClientFor("free-key-1");

        Assert.All(await SendAsync(client, 5), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));   // t = 0
        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.All(await SendAsync(client, 5), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));   // t = 500 ms
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/ping")).StatusCode);

        clock.Advance(TimeSpan.FromMilliseconds(500));     // t = 1000 ms: only the first 5 have left
        var batch = await SendAsync(client, 6);

        Assert.Equal(5, batch.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.TooManyRequests, batch[^1].StatusCode);
    }
}
