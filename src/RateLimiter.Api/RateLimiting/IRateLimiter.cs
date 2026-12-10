using RateLimiter.Api.ApiKeys;

namespace RateLimiter.Api.RateLimiting;

/// <summary>
/// Decides whether one more request for <paramref name="apiKey"/> fits its plan.
/// Must be shared across all instances (state lives outside the process) and atomic
/// under concurrent requests.
/// </summary>
public interface IRateLimiter
{
    Task<RateLimitDecision> AcquireAsync(string apiKey, Plan plan, CancellationToken cancellationToken = default);
}
