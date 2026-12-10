using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RateLimiter.Api.ApiKeys;

namespace RateLimiter.Api.UnitTests.Configuration;

/// <summary>Bad seed data stops the app at startup instead of failing on the first request.</summary>
/// <remarks>
/// Runs the app's own wiring (<c>AddApiKeys</c> over the shipped appsettings.json plus one bad value) and then
/// <see cref="IStartupValidator"/>, which is exactly what <c>ValidateOnStart</c> makes the host run when it starts.
/// Not through <c>WebApplicationFactory</c>: when its host fails to start, the factory sometimes reports an
/// <see cref="ObjectDisposedException"/> instead of the startup error (seen on the CI runners), which made this flaky.
/// </remarks>
public sealed class SeedValidationTests
{
    [Theory]
    [InlineData("RateLimiting:ApiKeys:gold-key", "Gold", "unknown plan 'Gold'")]
    [InlineData("RateLimiting:Plans:Free:Limit", "0", "Limit must be ≥ 1")]
    [InlineData("RateLimiting:Plans:Pro:WindowSeconds", "0", "WindowSeconds must be 1–3600")]
    public void Bad_seed_data_fails_startup(string key, string value, string expected)
    {
        using var services = Build(new() { [key] = value });

        var ex = Assert.Throws<OptionsValidationException>(services.GetRequiredService<IStartupValidator>().Validate);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Shipped_seed_passes_startup_validation()
    {
        using var services = Build([]);

        services.GetRequiredService<IStartupValidator>().Validate();
    }

    private static ServiceProvider Build(Dictionary<string, string?> overrides)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false)
            .AddInMemoryCollection(overrides)
            .Build();
        return new ServiceCollection().AddApiKeys(configuration).BuildServiceProvider();
    }
}
