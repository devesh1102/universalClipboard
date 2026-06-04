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

    private static ClipRecord CreateRecord(string text) => new()
    {
        ClipId = "20250101000000123-0000",
        SyncNamespace = "dev",
        CreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123),
        SourceMachine = "machine",
        Text = text,
        TextByteLength = Encoding.UTF8.GetByteCount(text),
        Sha256 = "hash"
    };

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
