using RateLimiter.Api.ApiKeys;
using RateLimiter.Api.Options;
using RateLimiter.Api.RateLimiting;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<RateLimitOptions>()
    .Bind(builder.Configuration.GetSection(RateLimitOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<RateLimitOptions>, RateLimitOptionsValidator>();

builder.Services.AddSingleton<IApiKeyStore, ConfigApiKeyStore>();
builder.Services.AddSingleton(TimeProvider.System);

// Connects when first resolved (the middleware resolves the limiter at startup). abortConnect=false in the
// connection string means a missing Redis does not crash startup; the multiplexer keeps retrying in the background.
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
    ConnectionMultiplexer.Connect(sp.GetRequiredService<IConfiguration>().GetConnectionString("Redis")
        ?? throw new InvalidOperationException("ConnectionStrings:Redis is not set.")));
builder.Services.AddSingleton<IRateLimiter, RedisSlidingWindowRateLimiter>();

var app = builder.Build();

// Shows which instance served the request, to see the load balancer spread calls.
app.Use((ctx, next) =>
{
    ctx.Response.Headers["X-Instance-Id"] = Environment.MachineName;
    return next(ctx);
});

app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/api"),
    api => api.UseMiddleware<RateLimitingMiddleware>());

app.MapGet("/api/ping", () => Results.Ok(new { status = "pong", instance = Environment.MachineName }));

// Liveness for docker compose; not rate limited.
app.MapGet("/health", () => Results.Ok());

app.Run();

public partial class Program;
