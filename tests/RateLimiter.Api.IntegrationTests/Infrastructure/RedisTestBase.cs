namespace RateLimiter.Api.IntegrationTests.Infrastructure;

/// <summary>Base for tests on the shared Redis: every test starts with empty state, so with full budgets.</summary>
public abstract class RedisTestBase(RedisFixture redis) : IAsyncLifetime
{
    protected RedisFixture Redis { get; } = redis;

    public Task InitializeAsync() => Redis.FlushAsync();

    public Task DisposeAsync() => Task.CompletedTask;
}
