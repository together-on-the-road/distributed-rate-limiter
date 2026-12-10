using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using RateLimiter.Api.ApiKeys;
using RateLimiter.Api.RateLimiting;

namespace RateLimiter.Tests;

/// <summary>
/// The task's requirements, one test (or more) each. All run against a real Redis.
/// Timing tests use a <see cref="FakeTimeProvider"/>, so they are exact and do not sleep; the Retry-After and
/// concurrency tests also run once on the real clock (Redis TIME), as in production.
/// </summary>
[Collection(RedisCollection.Name)]
public sealed class RequirementsTests(RedisFixture redis) : IAsyncLifetime
{
    // Half way through a clock second, so a 1 s rolling window always straddles a second boundary.
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, 500, TimeSpan.Zero);

    public Task InitializeAsync() => redis.FlushAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // §5: key lookup

    [Fact]
    public async Task Missing_key_returns_401()
    {
        await using var api = new ApiFactory(redis.ConnectionString);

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
        await using var api = new ApiFactory(redis.ConnectionString);

        var response = await api.ClientFor(key).GetAsync("/api/ping");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains(RateLimitingMiddleware.LimitHeader));
    }

    [Fact]
    public async Task Rejected_401_requests_do_not_spend_any_budget()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(redis.ConnectionString, clock);
        for (var i = 0; i < 20; i++) await api.ClientFor("nope").GetAsync("/api/ping");

        var codes = await SendAsync(api.ClientFor("free-key-1"), 10);

        Assert.All(codes, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
    }

    // §4: headers

    [Fact]
    public async Task Valid_key_response_has_limit_and_remaining_headers()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(redis.ConnectionString, clock);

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

    // §1: plans, per-key budgets

    [Fact]
    public async Task Free_key_gets_429_on_the_11th_request_within_a_second()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(redis.ConnectionString, clock);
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
        await using var api = new ApiFactory(redis.ConnectionString, clock);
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
        await using var api = new ApiFactory(redis.ConnectionString, clock);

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

    // §2: sliding window, not fixed

    [Fact]
    public async Task Limit_holds_over_a_rolling_window_not_aligned_to_the_clock()
    {
        var clock = new FakeTimeProvider(Start);           // xx:xx:00.500
        await using var api = new ApiFactory(redis.ConnectionString, clock);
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
        await using var api = new ApiFactory(redis.ConnectionString, clock);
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

    // Correctness: honest Retry-After

    [Fact]
    public async Task Retry_after_is_exactly_when_the_oldest_request_leaves_the_window()
    {
        var clock = new FakeTimeProvider(Start);
        await using var api = new ApiFactory(redis.ConnectionString, clock);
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
        await using var api = new ApiFactory(redis.ConnectionString);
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

    [Fact]
    public void Retry_After_header_rounds_up_to_whole_seconds()
    {
        Assert.Equal(1, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.FromMicroseconds(1)));
        Assert.Equal(1, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.FromSeconds(1)));
        Assert.Equal(2, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.FromMilliseconds(1001)));
        Assert.Equal(1, RateLimitingMiddleware.ToRetryAfterSeconds(TimeSpan.Zero));
    }

    // Correctness: concurrency

    [Fact]
    public async Task Concurrent_requests_never_exceed_the_limit()
    {
        // Three instances, 300 requests released at once on a frozen clock: exactly 10 may pass.
        var clock = new FakeTimeProvider(Start);
        await using var a = new ApiFactory(redis.ConnectionString, clock);
        await using var b = new ApiFactory(redis.ConnectionString, clock);
        await using var c = new ApiFactory(redis.ConnectionString, clock);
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
        await using var api = new ApiFactory(redis.ConnectionString);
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

    // §3: distribution

    [Fact]
    public async Task Limit_is_shared_across_instances()
    {
        var clock = new FakeTimeProvider(Start);
        await using var a = new ApiFactory(redis.ConnectionString, clock);
        await using var b = new ApiFactory(redis.ConnectionString, clock);
        await using var c = new ApiFactory(redis.ConnectionString, clock);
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

    // Helpers

    private static async Task<List<HttpResponseMessage>> SendAsync(HttpClient client, int count, Action? between = null)
    {
        var responses = new List<HttpResponseMessage>(count);
        for (var i = 0; i < count; i++)
        {
            responses.Add(await client.GetAsync("/api/ping"));
            between?.Invoke();
        }
        return responses;
    }

    private static string? Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var values) ? values.Single() : null;
}
