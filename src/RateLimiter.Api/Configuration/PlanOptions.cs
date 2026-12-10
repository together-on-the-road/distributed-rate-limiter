using System.ComponentModel.DataAnnotations;

namespace RateLimiter.Api.Configuration;

/// <summary>One plan's budget: <see cref="Limit"/> requests in any rolling window of <see cref="WindowSeconds"/>.</summary>
public sealed class PlanOptions
{
    /// <summary>Max requests allowed in any rolling window of <see cref="WindowSeconds"/>.</summary>
    [Range(1, int.MaxValue)]
    public int Limit { get; init; }

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 1;
}
