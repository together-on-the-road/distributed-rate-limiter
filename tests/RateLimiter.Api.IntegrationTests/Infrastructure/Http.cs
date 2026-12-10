namespace RateLimiter.Api.IntegrationTests.Infrastructure;

/// <summary>Shared helpers for sending pings and reading headers.</summary>
public static class Http
{
    /// <summary>Half way through a clock second, so a 1 s rolling window always straddles a second boundary.</summary>
    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, 500, TimeSpan.Zero);

    /// <summary>Sends <paramref name="count"/> pings one after another, running <paramref name="between"/> after each.</summary>
    public static async Task<List<HttpResponseMessage>> SendAsync(HttpClient client, int count, Action? between = null)
    {
        var responses = new List<HttpResponseMessage>(count);
        for (var i = 0; i < count; i++)
        {
            responses.Add(await client.GetAsync("/api/ping"));
            between?.Invoke();
        }
        return responses;
    }

    public static string? Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var values) ? values.Single() : null;
}
