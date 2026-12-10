using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RateLimiter.Api.ApiKeys;

namespace RateLimiter.Tests;

public sealed class SeedDataTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private IApiKeyStore Store => factory.Services.GetRequiredService<IApiKeyStore>();

    [Theory]
    [InlineData("free-key-1", "Free", 10)]
    [InlineData("free-key-2", "Free", 10)]
    [InlineData("pro-key-1", "Pro", 100)]
    [InlineData("pro-key-2", "Pro", 100)]
    public void Seeded_key_resolves_to_its_plan(string key, string plan, int limit)
    {
        Assert.True(Store.TryGetPlan(key, out var resolved));
        Assert.Equal(plan, resolved.Name);
        Assert.Equal(limit, resolved.Limit);
        Assert.Equal(TimeSpan.FromSeconds(1), resolved.Window);
    }

    [Fact]
    public void Unknown_key_does_not_resolve() =>
        Assert.False(Store.TryGetPlan("no-such-key", out _));
}
