using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace RateLimiter.Tests;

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

[CollectionDefinition(Name)]
public sealed class RedisCollection : ICollectionFixture<RedisFixture>
{
    public const string Name = "redis";
}

/// <summary>
/// One API instance on the shared Redis. Several of these on the same Redis model several replicas behind a balancer.
/// With a <paramref name="time"/> the limiter uses that clock instead of Redis TIME (deterministic timing tests).
/// </summary>
public sealed class ApiFactory(string redisConnectionString, TimeProvider? time = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Redis", redisConnectionString);
        if (time is not null)
            builder.ConfigureTestServices(s =>
            {
                s.RemoveAll<TimeProvider>();
                s.AddSingleton(time);
            });
    }

    public HttpClient ClientFor(string? apiKey)
    {
        var client = CreateClient();
        if (apiKey is not null) client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }
}
