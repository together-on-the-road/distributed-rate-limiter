using StackExchange.Redis;

namespace RateLimiter.Api.RateLimiting;

public static class RateLimitingExtensions
{
    /// <summary>Registers the Redis connection and the sliding-window limiter shared by every instance.</summary>
    public static IServiceCollection AddRedisRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);

        // Connects when first resolved (the middleware resolves the limiter at startup). abortConnect=false in the
        // connection string means a missing Redis does not crash startup; the multiplexer keeps retrying in the background.
        services.AddSingleton<IConnectionMultiplexer>(_ =>
            ConnectionMultiplexer.Connect(configuration.GetConnectionString("Redis")
                ?? throw new InvalidOperationException("ConnectionStrings:Redis is not set.")));
        services.AddSingleton<IRateLimiter, RedisSlidingWindowRateLimiter>();
        return services;
    }

    /// <summary>Applies key lookup and rate limiting to every request under <paramref name="pathPrefix"/>.</summary>
    public static IApplicationBuilder UseRateLimiting(this IApplicationBuilder app, PathString pathPrefix) =>
        app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments(pathPrefix),
            branch => branch.UseMiddleware<RateLimitingMiddleware>());
}
