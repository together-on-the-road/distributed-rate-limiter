using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;
using RateLimiter.Api.Configuration;

namespace RateLimiter.Api.ApiKeys;

/// <summary>In-memory key → plan map built once from <see cref="RateLimitOptions"/>.</summary>
public sealed class ConfigApiKeyStore : IApiKeyStore
{
    private readonly FrozenDictionary<string, Plan> _plansByKey;

    public ConfigApiKeyStore(IOptions<RateLimitOptions> options)
    {
        var o = options.Value;
        _plansByKey = o.ApiKeys.ToFrozenDictionary(
            kv => kv.Key,
            kv =>
            {
                var p = o.Plans[kv.Value];
                return new Plan(kv.Value, p.Limit, TimeSpan.FromSeconds(p.WindowSeconds));
            },
            StringComparer.Ordinal);
    }

    public bool TryGetPlan(string apiKey, [NotNullWhen(true)] out Plan? plan) =>
        _plansByKey.TryGetValue(apiKey, out plan);
}
