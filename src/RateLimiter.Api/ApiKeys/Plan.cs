namespace RateLimiter.Api.ApiKeys;

/// <summary>A resolved plan: its name, the request limit and the rolling window it applies to.</summary>
public sealed record Plan(string Name, int Limit, TimeSpan Window);
