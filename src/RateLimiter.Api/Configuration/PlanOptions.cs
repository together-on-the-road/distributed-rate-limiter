namespace RateLimiter.Api.Configuration;

/// <summary>
/// One plan's budget: <see cref="Limit"/> requests in any rolling window of <see cref="WindowSeconds"/>.
/// Validated by <see cref="RateLimitOptionsValidator"/> (DataAnnotations do not reach dictionary values).
/// </summary>
public sealed class PlanOptions
{
    /// <summary>Max requests allowed in any rolling window of <see cref="WindowSeconds"/>; at least 1.</summary>
    public int Limit { get; init; }

    /// <summary>Window length in seconds, 1–3600.</summary>
    public int WindowSeconds { get; init; } = 1;
}
