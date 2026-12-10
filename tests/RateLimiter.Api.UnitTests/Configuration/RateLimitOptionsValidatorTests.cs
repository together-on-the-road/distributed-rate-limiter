using RateLimiter.Api.Configuration;

namespace RateLimiter.Api.UnitTests.Configuration;

/// <summary>The validator on its own, without a host.</summary>
public sealed class RateLimitOptionsValidatorTests
{
    private static RateLimitOptions Seed(int limit = 10, int windowSeconds = 1, string keyPlan = "Free") => new()
    {
        Plans = { ["Free"] = new PlanOptions { Limit = limit, WindowSeconds = windowSeconds } },
        ApiKeys = { ["free-key-1"] = keyPlan },
    };

    [Fact]
    public void Valid_seed_passes() =>
        Assert.True(new RateLimitOptionsValidator().Validate(null, Seed()).Succeeded);

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var result = new RateLimitOptionsValidator().Validate(null, Seed(limit: 0, windowSeconds: 3601, keyPlan: "Gold"));

        Assert.True(result.Failed);
        Assert.Equal(3, result.Failures!.Count());
    }
}
