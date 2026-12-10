using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.ApiKeys;
using RateLimiter.Api.IntegrationTests.Infrastructure;
using RateLimiter.Api.RateLimiting;
using static RateLimiter.Api.IntegrationTests.Infrastructure.Http;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>Correctness: Retry-After is honest; a client that waits that long and retries succeeds.</summary>
[Collection(RedisCollection.Name)]
public sealed class RetryAfterTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Retry_after_is_exactly_when_the_oldest_request_leaves_the_window()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(Redis.ConnectionString, clock);
        var limiter = api.Services.GetRequiredService<IRateLimiter>();
        var free = new Plan("Free", 10, TimeSpan.FromSeconds(1));

        for (var i = 0; i < 10; i++) Assert.True((await limiter.AcquireAsync("free-key-1", free)).Allowed);
        clock.Advance(TimeSpan.FromMilliseconds(300));

        var rejected = await limiter.AcquireAsync("free-key-1", free);
        Assert.False(rejected.Allowed);
        Assert.Equal(0, rejected.Remaining);
        Assert.Equal(TimeSpan.FromMilliseconds(700), rejected.RetryAfter);

        clock.Advance(rejected.RetryAfter!.Value - TimeSpan.FromMicroseconds(1));
        Assert.False((await limiter.AcquireAsync("free-key-1", free)).Allowed);   // 1 µs early: still full

        clock.Advance(TimeSpan.FromMicroseconds(1));
        Assert.True((await limiter.AcquireAsync("free-key-1", free)).Allowed);    // on time: succeeds
    }

    [Fact]
    public async Task Response_429_has_Retry_After_and_waiting_that_long_succeeds()
    {
        // Real clock (Redis TIME), as in production: the header is whole seconds, rounded up.
        await using var api = new ApiFactory(Redis.ConnectionString);
        var client = api.ClientFor("free-key-1");

        var burst = await SendAsync(client, 11);
        var rejected = burst[^1];
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        var retryAfter = rejected.Headers.RetryAfter?.Delta;
        Assert.NotNull(retryAfter);
        Assert.Equal(TimeSpan.FromSeconds(1), retryAfter.Value);   // 1 s window → at most 1 s to wait

        await Task.Delay(retryAfter.Value);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/ping")).StatusCode);
    }
}
