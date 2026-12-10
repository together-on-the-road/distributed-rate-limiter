using Microsoft.Extensions.Options;

namespace RateLimiter.Api.Options;

/// <summary>Fails startup if a key points at a plan that does not exist.</summary>
public sealed class RateLimitOptionsValidator : IValidateOptions<RateLimitOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitOptions options)
    {
        var unknown = options.ApiKeys
            .Where(kv => !options.Plans.ContainsKey(kv.Value))
            .Select(kv => $"key '{kv.Key}' → plan '{kv.Value}'")
            .ToList();

        return unknown.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"API keys reference unknown plans: {string.Join(", ", unknown)}");
    }
}
