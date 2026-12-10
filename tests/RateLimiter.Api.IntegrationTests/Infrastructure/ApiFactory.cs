using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace RateLimiter.Api.IntegrationTests.Infrastructure;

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
