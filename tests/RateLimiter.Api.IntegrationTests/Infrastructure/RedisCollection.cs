namespace RateLimiter.Api.IntegrationTests.Infrastructure;

/// <summary>Tests in this collection share one <see cref="RedisFixture"/> and run one class at a time.</summary>
[CollectionDefinition(Name)]
public sealed class RedisCollection : ICollectionFixture<RedisFixture>
{
    public const string Name = "redis";
}
