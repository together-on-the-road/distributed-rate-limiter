using System.Net;

namespace RateLimiter.Tests;

[Collection(RedisCollection.Name)]
public sealed class PingTests(RedisFixture redis) : IAsyncLifetime
{
    public Task InitializeAsync() => redis.FlushAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Ping_returns_200()
    {
        await using var api = new ApiFactory(redis.ConnectionString);
        var client = api.ClientFor("free-key-1");

        var response = await client.GetAsync("/api/ping");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Instance-Id"));
    }

    [Fact]
    public async Task Health_is_not_rate_limited_and_needs_no_key()
    {
        await using var api = new ApiFactory(redis.ConnectionString);
        var client = api.ClientFor(null);

        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }
}
