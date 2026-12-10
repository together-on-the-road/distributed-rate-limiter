using Microsoft.Extensions.Options;

namespace RateLimiter.Api.Configuration;

/// <summary>
/// Fails startup on bad seed data: a plan with a non-positive limit or window, or a key pointing at a plan
/// that does not exist. (DataAnnotations do not recurse into dictionary values, so plans are checked here.)
/// </summary>
public sealed class RateLimitOptionsValidator : IValidateOptions<RateLimitOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitOptions options)
    {
        var errors = new List<string>();

        foreach (var (planName, plan) in options.Plans)
        {
            if (plan.Limit < 1)
                errors.Add($"plan '{planName}': Limit must be ≥ 1 (was {plan.Limit})");
            if (plan.WindowSeconds is < 1 or > 3600)
                errors.Add($"plan '{planName}': WindowSeconds must be 1–3600 (was {plan.WindowSeconds})");
        }

        foreach (var (key, planName) in options.ApiKeys)
        {
            if (!options.Plans.ContainsKey(planName))
                errors.Add($"key '{key}' references unknown plan '{planName}'");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
