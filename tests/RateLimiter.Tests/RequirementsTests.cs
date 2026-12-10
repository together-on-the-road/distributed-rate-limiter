namespace RateLimiter.Tests;

/// <summary>
/// The task's requirements as a to-do list. Remove Skip and write each test as you implement it.
/// Endpoint tests: WebApplicationFactory&lt;Program&gt; (see PingTests). Redis-backed and cross-instance tests
/// need a real Redis (e.g. `docker run -p 6379:6379 redis:7-alpine` or Testcontainers) and, for timing,
/// a fake TimeProvider (the limiter takes TimeProvider via DI).
/// </summary>
public sealed class RequirementsTests
{
    private const string Todo = "TODO: implement";

    [Fact(Skip = Todo)] public Task Missing_key_returns_401() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Unknown_key_returns_401() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Valid_key_response_has_limit_and_remaining_headers() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Free_key_gets_429_on_the_11th_request_within_a_second() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Pro_key_gets_429_on_the_101st_request_within_a_second() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Two_keys_on_the_same_plan_do_not_share_a_budget() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Limit_holds_over_a_rolling_window_not_aligned_to_the_clock() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Response_429_has_Retry_After_and_waiting_that_long_succeeds() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Concurrent_requests_never_exceed_the_limit() => Task.CompletedTask;
    [Fact(Skip = Todo)] public Task Limit_is_shared_across_instances() => Task.CompletedTask;
}
