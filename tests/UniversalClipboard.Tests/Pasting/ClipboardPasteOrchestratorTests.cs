using System.Text;
using UniversalClipboard.Clips;
using UniversalClipboard.Configuration;
using UniversalClipboard.Pasting;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using Xunit;

namespace UniversalClipboard.Tests.Pasting;

public sealed class ClipboardPasteOrchestratorTests
{
    [Fact]
    public async Task ReadRecentAsyncReturnsRecentTextWithoutRequiringUploadEnabled()
    {
        var redisClient = new FakeRedisClipReadClient
        {
            Records = [CreateRecord("downloaded text")]
        };
        var orchestrator = CreateOrchestrator(
            EnabledConfig() with { UploadEnabled = false },
            redisClient: redisClient);

        var result = await orchestrator.ReadRecentAsync(20);

        Assert.True(result.HasItems);
        var item = Assert.Single(result.Items);
        Assert.Equal("downloaded text", item.Text);
        Assert.Equal(15, item.TextByteLength);
        Assert.Equal("dev", redisClient.SyncNamespace);
        Assert.Equal(20, redisClient.MaxItemCount);
        Assert.Equal("example.redis.cache.windows.net:6380", redisClient.ConnectionOptions?.Diagnostics.SafeEndpoint);
        Assert.DoesNotContain("downloaded text", result.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadRecentAsyncSkipsWhenConfigurationIsMissing()
    {
        var result = await CreateOrchestrator(config: null).ReadRecentAsync(20);

        Assert.Equal(ClipboardPasteReadDisposition.Skipped, result.Disposition);
        Assert.Equal(ClipboardPasteSkipReason.NotConfigured, result.SkipReason);
    }

    [Fact]
    public async Task ReadRecentAsyncSkipsWhenSecretIsMissing()
    {
        var result = await CreateOrchestrator(EnabledConfig(), secret: null).ReadRecentAsync(20);

        Assert.Equal(ClipboardPasteReadDisposition.Skipped, result.Disposition);
        Assert.Equal(ClipboardPasteSkipReason.MissingSecret, result.SkipReason);
    }

    [Fact]
    public async Task ReadRecentAsyncMapsEmptyRedisHistoryToNoClip()
    {
        var result = await CreateOrchestrator(
                EnabledConfig(),
                redisClient: new FakeRedisClipReadClient { Records = [] })
            .ReadRecentAsync(20);

        Assert.Equal(ClipboardPasteReadDisposition.Skipped, result.Disposition);
        Assert.Equal(ClipboardPasteSkipReason.NoClip, result.SkipReason);
    }

    [Fact]
    public async Task ReadRecentAsyncReportsRedisUnavailableWithoutLeakingSecret()
    {
        var redisClient = new FakeRedisClipReadClient
        {
            Exception = new TimeoutException("secret should not surface")
        };

        var result = await CreateOrchestrator(EnabledConfig(), redisClient: redisClient)
            .ReadRecentAsync(20);

        Assert.Equal(ClipboardPasteReadDisposition.Failed, result.Disposition);
        Assert.Equal(ClipboardPasteFailureReason.RedisUnavailable, result.FailureReason);
        Assert.DoesNotContain("secret", result.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReadRecentAsyncCollapsesDuplicateTextRecordsKeepingNewestCreatedUtc()
    {
        var newestCreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_456);
        var olderCreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123);
        var redisClient = new FakeRedisClipReadClient
        {
            Records =
            [
                CreateRecord(
                    "downloaded text",
                    sha256: CreateHash('a'),
                    createdUtc: newestCreatedUtc,
                    clipId: "20250101000000456-0000"),
                CreateRecord(
                    "downloaded text",
                    sha256: CreateHash('a'),
                    createdUtc: olderCreatedUtc,
                    clipId: "20250101000000123-0001")
            ]
        };

        var result = await CreateOrchestrator(EnabledConfig(), redisClient: redisClient)
            .ReadRecentAsync(20);

        var item = Assert.Single(result.Items);
        Assert.Equal("downloaded text", item.Text);
        Assert.Equal(15, item.TextByteLength);
        Assert.Equal(newestCreatedUtc, item.CreatedUtc);
    }

    [Fact]
    public async Task ReadRecentAsyncPreservesOrderForDistinctTextRecords()
    {
        var newestCreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_789);
        var middleCreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_456);
        var oldestCreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123);
        var redisClient = new FakeRedisClipReadClient
        {
            Records =
            [
                CreateRecord("newest", sha256: CreateHash('b'), createdUtc: newestCreatedUtc),
                CreateRecord("middle", sha256: CreateHash('c'), createdUtc: middleCreatedUtc),
                CreateRecord("oldest", sha256: CreateHash('d'), createdUtc: oldestCreatedUtc)
            ]
        };

        var result = await CreateOrchestrator(EnabledConfig(), redisClient: redisClient)
            .ReadRecentAsync(20);

        Assert.Collection(
            result.Items,
            item =>
            {
                Assert.Equal("newest", item.Text);
                Assert.Equal(newestCreatedUtc, item.CreatedUtc);
            },
            item =>
            {
                Assert.Equal("middle", item.Text);
                Assert.Equal(middleCreatedUtc, item.CreatedUtc);
            },
            item =>
            {
                Assert.Equal("oldest", item.Text);
                Assert.Equal(oldestCreatedUtc, item.CreatedUtc);
            });
    }

    [Fact]
    public async Task ReadRecentAsyncFallsBackToExactTextWhenHashIsInvalid()
    {
        var newestCreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_456);
        var olderCreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123);
        var redisClient = new FakeRedisClipReadClient
        {
            Records =
            [
                CreateRecord(
                    "downloaded text",
                    sha256: CreateHash('e'),
                    createdUtc: newestCreatedUtc,
                    clipId: "20250101000000456-0000"),
                CreateRecord(
                    "downloaded text",
                    sha256: "not-a-valid-sha256",
                    createdUtc: olderCreatedUtc,
                    clipId: "20250101000000123-0001")
            ]
        };

        var result = await CreateOrchestrator(EnabledConfig(), redisClient: redisClient)
            .ReadRecentAsync(20);

        var item = Assert.Single(result.Items);
        Assert.Equal(newestCreatedUtc, item.CreatedUtc);
    }

    private static ClipboardPasteOrchestrator CreateOrchestrator(
        AppConfig? config,
        string? secret = "redis-secret",
        FakeRedisClipReadClient? redisClient = null)
    {
        redisClient ??= new FakeRedisClipReadClient();
        return new ClipboardPasteOrchestrator(
            new FakeAppConfigStore(config),
            new RedisConnectionOptionsFactory(new FakeSecretStore(secret)),
            redisClient);
    }

    private static AppConfig EnabledConfig() => new()
    {
        SyncNamespace = "dev",
        RedisEndpoint = "example.redis.cache.windows.net:6380",
        UploadEnabled = true
    };

    private static ClipRecord CreateRecord(
        string text,
        string sha256 = "hash",
        DateTimeOffset? createdUtc = null,
        string clipId = "20250101000000123-0000") => new()
    {
        ClipId = clipId,
        SyncNamespace = "dev",
        CreatedUtc = createdUtc ?? DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123),
        SourceMachine = "machine",
        Text = text,
        TextByteLength = Encoding.UTF8.GetByteCount(text),
        Sha256 = sha256
    };

    private static string CreateHash(char character) => new(character, 64);

    private sealed class FakeAppConfigStore(AppConfig? config) : IAppConfigStore
    {
        public ValueTask<AppConfig?> LoadAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(config);

        public ValueTask SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeSecretStore(string? secret) : ISecretStore
    {
        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(secret);

        public ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeRedisClipReadClient : IRedisClipReadClient
    {
        public IReadOnlyList<ClipRecord> Records { get; init; } =
            [CreateRecord("downloaded text")];

        public Exception? Exception { get; init; }

        public RedisConnectionOptions? ConnectionOptions { get; private set; }

        public string? SyncNamespace { get; private set; }

        public int MaxItemCount { get; private set; }

        public Task<IReadOnlyList<ClipRecord>> ReadRecentAsync(
            RedisConnectionOptions connectionOptions,
            string syncNamespace,
            int maxClipCount,
            CancellationToken cancellationToken = default)
        {
            ConnectionOptions = connectionOptions;
            SyncNamespace = syncNamespace;
            MaxItemCount = maxClipCount;
            if (Exception is not null)
            {
                throw Exception;
            }

            return Task.FromResult(Records);
        }
    }
}
