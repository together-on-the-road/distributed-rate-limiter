namespace RateLimiter.Tests;

/// <summary>
/// The task's requirements as a to-do list. Remove Skip and write each test as you implement it.
/// </summary>
public sealed class RequirementsTests
{
    private const string Todo = "TODO: implement";

    [Fact(Skip = Todo)] public void Missing_key_returns_401() { }
    [Fact(Skip = Todo)] public void Unknown_key_returns_401() { }
    [Fact(Skip = Todo)] public void Valid_key_response_has_limit_and_remaining_headers() { }
    [Fact(Skip = Todo)] public void Free_key_gets_429_on_the_11th_request_within_a_second() { }
    [Fact(Skip = Todo)] public void Pro_key_gets_429_on_the_101st_request_within_a_second() { }
    [Fact(Skip = Todo)] public void Two_keys_on_the_same_plan_do_not_share_a_budget() { }
    [Fact(Skip = Todo)] public void Limit_holds_over_a_rolling_window_not_aligned_to_the_clock() { }
    [Fact(Skip = Todo)] public void Response_429_has_Retry_After_and_waiting_that_long_succeeds() { }
    [Fact(Skip = Todo)] public void Concurrent_requests_never_exceed_the_limit() { }
    [Fact(Skip = Todo)] public void Limit_is_shared_across_instances() { }
}
