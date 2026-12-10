using RateLimiter.Api.ApiKeys;
using RateLimiter.Api.Diagnostics;
using RateLimiter.Api.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddApiKeys(builder.Configuration)
    .AddRedisRateLimiting(builder.Configuration);

var app = builder.Build();

app.UseInstanceIdHeader();
app.UseRateLimiting("/api");

app.MapGet("/api/ping", () => Results.Ok(new { status = "pong", instance = Environment.MachineName }));

// Liveness for docker compose; not rate limited.
app.MapGet("/health", () => Results.Ok());

app.Run();

// Lets the tests reference the app (WebApplicationFactory<Program>).
public partial class Program;
