using UniversalClipboard.Redis;
using Xunit;

namespace UniversalClipboard.Tests.Redis;

public sealed class RedisConnectionCheckClientTests
{
    [Fact]
    public async Task CheckReadAsyncReadsClipSetLengthWithoutReadingMembers()
    {
        var operations = new FakeRedisConnectionCheckOperations();
        var client = new RedisConnectionCheckClient(operations);

        var result = await client.CheckReadAsync(Options(), "dev");

        Assert.True(result.Succeeded);
        Assert.Equal(RedisConnectionCheckKind.Read, result.Kind);
        Assert.Equal("example.redis.cache.windows.net:6380", result.SafeEndpoint);
        Assert.Equal("uc:dev:clips", operations.ReadSortedSetKey);
        Assert.Empty(operations.WriteProbeKeys);
    }

    [Fact]
    public async Task CheckWriteAsyncWritesTemporaryProbeOutsideClipSetAndDeletesIt()
    {
        var operations = new FakeRedisConnectionCheckOperations();
        var client = new RedisConnectionCheckClient(operations);

        var result = await client.CheckWriteAsync(Options(), "dev");

        Assert.True(result.Succeeded);
        var probeKey = Assert.Single(operations.WriteProbeKeys);
        Assert.StartsWith("uc:dev:connection-check:", probeKey, StringComparison.Ordinal);
        Assert.DoesNotContain(":clips", probeKey, StringComparison.Ordinal);
        Assert.All(operations.WriteProbeMembers, value => Assert.False(string.IsNullOrWhiteSpace(value)));
        Assert.All(operations.WriteProbeExpiries, expiry => Assert.True(expiry > TimeSpan.Zero));
    }

    [Fact]
    public async Task CheckWriteAsyncReportsCleanupFailureWithoutLeakingProbeValue()
    {
        var operations = new FakeRedisConnectionCheckOperations
        {
            WriteResult = new RedisProbeWriteResult(Wrote: true, ExpirySet: true, Deleted: false)
        };
        var client = new RedisConnectionCheckClient(operations);

        var result = await client.CheckWriteAsync(Options(), "dev");

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Contains("could not remove", error, StringComparison.Ordinal);
        Assert.DoesNotContain(Assert.Single(operations.WriteProbeMembers), error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckWriteAsyncReportsWriteFailureWithoutLeakingProbeMember()
    {
        var operations = new FakeRedisConnectionCheckOperations
        {
            WriteResult = new RedisProbeWriteResult(Wrote: false, ExpirySet: false, Deleted: false)
        };
        var client = new RedisConnectionCheckClient(operations);

        var result = await client.CheckWriteAsync(Options(), "dev");

        Assert.False(result.Succeeded);
        Assert.Contains("could not create", Assert.Single(result.Errors), StringComparison.Ordinal);
        Assert.DoesNotContain(Assert.Single(operations.WriteProbeMembers), result.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bad namespace")]
    public async Task ChecksReturnValidationFailureForInvalidNamespace(string syncNamespace)
    {
        var operations = new FakeRedisConnectionCheckOperations();
        var client = new RedisConnectionCheckClient(operations);

        var readResult = await client.CheckReadAsync(Options(), syncNamespace);
        var writeResult = await client.CheckWriteAsync(Options(), syncNamespace);

        Assert.False(readResult.Succeeded);
        Assert.False(writeResult.Succeeded);
        Assert.Null(operations.ReadSortedSetKey);
        Assert.Empty(operations.WriteProbeKeys);
    }

    private static RedisConnectionOptions Options()
    {
        var configurationOptions = StackExchange.Redis.ConfigurationOptions.Parse(
            "example.redis.cache.windows.net:6380");
        configurationOptions.Ssl = true;
        configurationOptions.AllowAdmin = false;

        return new RedisConnectionOptions(
            configurationOptions,
            new RedisConnectionDiagnostics(
                "example.redis.cache.windows.net",
                6380,
                Ssl: true,
                AllowAdmin: false));
    }

    private sealed class FakeRedisConnectionCheckOperations : IRedisConnectionCheckOperations
    {
        public string? ReadSortedSetKey { get; private set; }

        public List<string> WriteProbeKeys { get; } = [];

        public List<string> WriteProbeMembers { get; } = [];

        public List<TimeSpan> WriteProbeExpiries { get; } = [];

        public RedisProbeWriteResult WriteResult { get; init; } =
            new(Wrote: true, ExpirySet: true, Deleted: true);

        public Task ReadSortedSetLengthAsync(
            RedisConnectionOptions connectionOptions,
            string sortedSetKey,
            CancellationToken cancellationToken)
        {
            ReadSortedSetKey = sortedSetKey;
            return Task.CompletedTask;
        }

        public Task<RedisProbeWriteResult> WriteProbeAsync(
            RedisConnectionOptions connectionOptions,
            string probeKey,
            string probeMember,
            TimeSpan expiry,
            CancellationToken cancellationToken)
        {
            WriteProbeKeys.Add(probeKey);
            WriteProbeMembers.Add(probeMember);
            WriteProbeExpiries.Add(expiry);
            return Task.FromResult(WriteResult);
        }
    }
}
