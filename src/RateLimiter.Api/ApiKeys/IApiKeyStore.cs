using System.Diagnostics.CodeAnalysis;

namespace RateLimiter.Api.ApiKeys;

/// <summary>Looks up the plan of an API key from seed data. No real authentication (out of scope).</summary>
public interface IApiKeyStore
{
    bool TryGetPlan(string apiKey, [NotNullWhen(true)] out Plan? plan);
}
