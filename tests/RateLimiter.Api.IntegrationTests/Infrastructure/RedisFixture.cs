using StackExchange.Redis;
using Testcontainers.Redis;

namespace RateLimiter.Api.IntegrationTests.Infrastructure;

/// <summary>One real Redis (Testcontainers, needs Docker) shared by every test in <see cref="RedisCollection"/>.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _container = new RedisBuilder("redis:7.4-alpine").Build();
    private ConnectionMultiplexer? _admin;

    public string ConnectionString => _container.GetConnectionString() + ",abortConnect=false,allowAdmin=true";

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        _admin = await ConnectionMultiplexer.ConnectAsync(ConnectionString);
    }

    /// <summary>Clears all rate-limit state so each test starts with full budgets.</summary>
    public Task FlushAsync() => _admin!.GetServer(_admin.GetEndPoints()[0]).FlushDatabaseAsync();

    public async Task DisposeAsync()
    {
        if (_admin is not null) await _admin.DisposeAsync();
        await _container.DisposeAsync();
    }
}
