using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.ApiKeys;
using RateLimiter.Api.IntegrationTests.Infrastructure;
using RateLimiter.Api.RateLimiting;
using static RateLimiter.Api.IntegrationTests.Infrastructure.Http;

namespace RateLimiter.Api.IntegrationTests.Requirements;

/// <summary>Correctness: concurrent requests from several instances never let an extra request through.</summary>
[Collection(RedisCollection.Name)]
public sealed class ConcurrencyTests(RedisFixture redis) : RedisTestBase(redis)
{
    [Fact]
    public async Task Concurrent_requests_never_exceed_the_limit()
    {
        // Three instances, 300 requests released at once on a frozen clock: exactly 10 may pass.
        var clock = new FakeTimeProvider(Start);
        await using var a = new ApiFactory(Redis.ConnectionString, clock);
        await using var b = new ApiFactory(Redis.ConnectionString, clock);
        await using var c = new ApiFactory(Redis.ConnectionString, clock);
        var clients = new[] { a.ClientFor("free-key-1"), b.ClientFor("free-key-1"), c.ClientFor("free-key-1") };

        using var gate = new SemaphoreSlim(0);
        var tasks = Enumerable.Range(0, 300).Select(i => Task.Run(async () =>
        {
            await gate.WaitAsync();
            return await clients[i % 3].GetAsync("/api/ping");
        })).ToArray();
        gate.Release(tasks.Length);
        var responses = await Task.WhenAll(tasks);

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(290, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        // Each allowed request saw a distinct remaining count: 9, 8, …, 0.
        Assert.Equal(
            Enumerable.Range(0, 10).Select(i => i.ToString()).ToHashSet(),
            responses.Where(r => r.StatusCode == HttpStatusCode.OK)
                .Select(r => Header(r, RateLimitingMiddleware.RemainingHeader)!).ToHashSet());
    }

    [Fact]
    public async Task Concurrent_limiter_calls_on_the_real_clock_admit_exactly_the_limit()
    {
        // Production path (Redis TIME). Fired well within one window, so exactly the limit may pass.
        await using var api = new ApiFactory(Redis.ConnectionString);
        var limiter = api.Services.GetRequiredService<IRateLimiter>();
        var pro = new Plan("Pro", 100, TimeSpan.FromSeconds(1));
        await limiter.AcquireAsync("pro-key-2", pro);   // warm up the connection and script cache

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var decisions = await Task.WhenAll(Enumerable.Range(0, 1000)
            .Select(_ => Task.Run(() => limiter.AcquireAsync("pro-key-1", pro))));
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(900),
            $"Burst took {stopwatch.Elapsed}; it must fit in one window for the count to be meaningful.");
        Assert.Equal(100, decisions.Count(d => d.Allowed));
    }
}
