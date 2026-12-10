using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace RateLimiter.Api.UnitTests.Configuration;

/// <summary>Bad seed data stops the app at startup instead of failing on the first request.</summary>
public sealed class SeedValidationTests
{
    [Theory]
    [InlineData("RateLimiting:ApiKeys:gold-key", "Gold", "unknown plan 'Gold'")]
    [InlineData("RateLimiting:Plans:Free:Limit", "0", "Limit must be ≥ 1")]
    [InlineData("RateLimiting:Plans:Pro:WindowSeconds", "0", "WindowSeconds must be 1–3600")]
    public void Bad_seed_data_fails_startup(string key, string value, string expected)
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting(key, value));

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains(expected, ex.Message);
    }
}
