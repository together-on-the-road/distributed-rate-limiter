namespace RateLimiter.Api.Diagnostics;

public static class InstanceIdExtensions
{
    public const string InstanceIdHeader = "X-Instance-Id";

    /// <summary>Adds <c>X-Instance-Id</c> to every response, to see the load balancer spread calls across replicas.</summary>
    public static IApplicationBuilder UseInstanceIdHeader(this IApplicationBuilder app) =>
        app.Use((ctx, next) =>
        {
            ctx.Response.Headers[InstanceIdHeader] = Environment.MachineName;
            return next(ctx);
        });
}
