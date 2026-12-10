using System.ComponentModel.DataAnnotations;

namespace RateLimiter.Api.Options;

/// <summary>
/// Seed data for plans and API keys, bound from the "RateLimiting" section of appsettings.json.
/// Plans stay fixed while the service runs (task: out of scope to change them at runtime).
/// </summary>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Plan name → plan definition, e.g. "Free" → 10 req / 1 s.</summary>
    [Required, MinLength(1)]
    public Dictionary<string, PlanOptions> Plans { get; init; } = new();

    /// <summary>API key → plan name. Every key has its own budget, even on the same plan.</summary>
    [Required, MinLength(1)]
    public Dictionary<string, string> ApiKeys { get; init; } = new();
}

public sealed class PlanOptions
{
    /// <summary>Max requests allowed in any rolling window of <see cref="WindowSeconds"/>.</summary>
    [Range(1, int.MaxValue)]
    public int Limit { get; init; }

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 1;
}
