using Microsoft.Extensions.Options;
using RateLimiter.Api.Configuration;

namespace RateLimiter.Api.ApiKeys;

public static class ApiKeysServiceCollectionExtensions
{
    /// <summary>
    /// Binds the plans and keys seed (section <see cref="RateLimitOptions.SectionName"/>), validates it at startup and
    /// registers the key → plan lookup.
    /// </summary>
    public static IServiceCollection AddApiKeys(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddOptions<RateLimitOptions>()
            .Bind(configuration.GetSection(RateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<RateLimitOptions>, RateLimitOptionsValidator>();

        services.AddSingleton<IApiKeyStore, ConfigApiKeyStore>();
        return services;
    }
}
