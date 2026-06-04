using UniversalClipboard.Clipboard;
using UniversalClipboard.Clips;
using UniversalClipboard.Configuration;
using UniversalClipboard.Hashing;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using UniversalClipboard.Status;
using UniversalClipboard.SystemServices;
using UniversalClipboard.Uploads;
using Xunit;

namespace UniversalClipboard.Tests.Uploads;

public sealed class ClipboardUploadOrchestratorTests
{
    private static readonly DateTimeOffset ObservedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_599_000);
    private static readonly DateTimeOffset CreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123);

    [Fact]
    public async Task UploadAsyncSkipsWhenConfigurationIsMissing()
    {
        var context = CreateContext(config: null);

        var result = await context.Orchestrator.UploadAsync(Candidate("hello"));

        AssertSkipped(result, ClipboardUploadSkipReason.NotConfigured, expectedBytes: 5);
        Assert.Empty(context.RedisClient.Writes);
        AssertStatus(
            context,
            AppStatusState.NotConfigured,
            skipReason: ClipboardUploadSkipReason.NotConfigured,
            textByteLength: 5);
    }

    [Fact]
    public async Task UploadAsyncSkipsWhenAppIsPaused()
    {
        var context = CreateContext(new AppConfig
        {
            SyncNamespace = "dev",
            UploadEnabled = false
        });

        var result = await context.Orchestrator.UploadAsync(Candidate("hello"));

        AssertSkipped(result, ClipboardUploadSkipReason.AppPaused, expectedBytes: 5);
        Assert.Empty(context.RedisClient.Writes);
        AssertStatus(
            context,
            AppStatusState.Paused,
            skipReason: ClipboardUploadSkipReason.AppPaused,
            textByteLength: 5);
    }

    [Fact]
    public async Task UploadAsyncSkipsInvalidConfigBeforeResolvingRedis()
    {
        var context = CreateContext(new AppConfig
        {
            SyncNamespace = "bad:namespace",
            RedisEndpoint = "example.redis.cache.windows.net:6380",
            UploadEnabled = true
        });

        var result = await context.Orchestrator.UploadAsync(Candidate("hello"));

        AssertSkipped(result, ClipboardUploadSkipReason.NotConfigured, expectedBytes: 5);
        Assert.Empty(context.RedisClient.Writes);
        Assert.Equal(0, context.SecretStore.GetCalls);
        AssertStatus(
            context,
            AppStatusState.NotConfigured,
            skipReason: ClipboardUploadSkipReason.NotConfigured,
            textByteLength: 5);
    }

    [Fact]
    public async Task UploadAsyncSkipsSecretBearingEndpointWithoutLeakingStatus()
    {
        var context = CreateContext(new AppConfig
        {
            SyncNamespace = "dev",
            RedisEndpoint = "example.redis.cache.windows.net:6380,password=super-secret",
            UploadEnabled = true
        });

        var result = await context.Orchestrator.UploadAsync(Candidate("sensitive clipboard text"));

        AssertSkipped(result, ClipboardUploadSkipReason.NotConfigured, expectedBytes: 24);
        Assert.Empty(context.RedisClient.Writes);
        var status = Assert.Single(context.StatusSink.Updates.TakeLast(1));
        var displayText = status.ToDisplayText();
        Assert.Equal(AppStatusState.NotConfigured, status.State);
        Assert.Equal(ClipboardUploadSkipReason.NotConfigured, status.SkipReason);
        Assert.Equal(24, status.TextByteLength);
        Assert.Contains("example.redis.cache.windows.net:6380", displayText);
        Assert.DoesNotContain("sensitive clipboard text", displayText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("super-secret", displayText);
        Assert.DoesNotContain("password", displayText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("uc:dev:clips", displayText);
    }

    [Fact]
    public async Task UploadAsyncSkipsEmptyTextBeforeResolvingRedis()
    {
        var context = CreateContext(EnabledConfig());

        var result = await context.Orchestrator.UploadAsync(Candidate(string.Empty));

        AssertSkipped(result, ClipboardUploadSkipReason.EmptyText, expectedBytes: 0);
        Assert.Empty(context.RedisClient.Writes);
        AssertStatus(
            context,
            AppStatusState.UploadSkipped,
            skipReason: ClipboardUploadSkipReason.EmptyText,
            textByteLength: 0);
    }

    [Fact]
    public async Task UploadAsyncSkipsTooLargeTextBeforeResolvingRedis()
    {
        var context = CreateContext(EnabledConfig(maxTextBytes: 4));

        var result = await context.Orchestrator.UploadAsync(Candidate("12345"));

        AssertSkipped(result, ClipboardUploadSkipReason.TooLarge, expectedBytes: 5);
        Assert.Empty(context.RedisClient.Writes);
        AssertStatus(
            context,
            AppStatusState.UploadSkipped,
            skipReason: ClipboardUploadSkipReason.TooLarge,
            textByteLength: 5);
    }

    [Fact]
    public async Task UploadAsyncSkipsWhenRedisSecretIsMissing()
    {
        var context = CreateContext(EnabledConfig(), secret: null);

        var result = await context.Orchestrator.UploadAsync(Candidate("hello"));

        AssertSkipped(result, ClipboardUploadSkipReason.MissingSecret, expectedBytes: 5);
        Assert.Empty(context.RedisClient.Writes);
        AssertStatus(
            context,
            AppStatusState.NotConfigured,
            skipReason: ClipboardUploadSkipReason.MissingSecret,
            textByteLength: 5);
    }

    [Fact]
    public async Task UploadAsyncWritesClipRecordAndReportsSuccess()
    {
        var context = CreateContext(EnabledConfig(historyLimit: 7));

        var result = await context.Orchestrator.UploadAsync(Candidate("hello"));

        Assert.Equal(ClipboardUploadDisposition.Uploaded, result.Disposition);
        Assert.Equal("clip-1", result.ClipId);
        Assert.Equal(5, result.TextByteLength);
        Assert.Null(result.SkipReason);
        Assert.Null(result.FailureReason);

        var write = Assert.Single(context.RedisClient.Writes);
        Assert.Equal("clip-1", write.Record.ClipId);
        Assert.Equal("dev", write.Record.SyncNamespace);
        Assert.Equal(CreatedUtc, write.Record.CreatedUtc);
        Assert.Equal("machine-a", write.Record.SourceMachine);
        Assert.Equal("hello", write.Record.Text);
        Assert.Equal(5, write.Record.TextByteLength);
        Assert.Equal(new Sha256ClipHashProvider().ComputeSha256Hex("hello"), write.Record.Sha256);
        Assert.Equal(7, write.WriteOptions.HistoryLimit);
        Assert.Equal("example.redis.cache.windows.net:6380", write.ConnectionOptions.Diagnostics.SafeEndpoint);

        Assert.Contains(
            context.StatusSink.Updates,
            update => update.State == AppStatusState.Uploading && update.TextByteLength == 5);
        AssertStatus(
            context,
            AppStatusState.UploadSucceeded,
            textByteLength: 5);
    }

    [Fact]
    public async Task UploadAsyncSkipsDuplicateOnlyAfterSuccessfulUpload()
    {
        var context = CreateContext(EnabledConfig());

        var first = await context.Orchestrator.UploadAsync(Candidate("hello"));
        var duplicate = await context.Orchestrator.UploadAsync(Candidate("hello"));

        Assert.Equal(ClipboardUploadDisposition.Uploaded, first.Disposition);
        AssertSkipped(duplicate, ClipboardUploadSkipReason.Duplicate, expectedBytes: 5);
        Assert.Single(context.RedisClient.Writes);
        AssertStatus(
            context,
            AppStatusState.UploadSkipped,
            skipReason: ClipboardUploadSkipReason.Duplicate,
            textByteLength: 5);
    }

    [Fact]
    public async Task UploadAsyncDoesNotRecordDedupHashWhenRedisWriteFails()
    {
        var redisClient = new FakeRedisClipUploadClient();
        redisClient.Exceptions.Enqueue(new TimeoutException("Simulated Redis timeout."));
        var context = CreateContext(EnabledConfig(), redisClient: redisClient);

        var failed = await context.Orchestrator.UploadAsync(Candidate("hello"));
        var retry = await context.Orchestrator.UploadAsync(Candidate("hello"));

        Assert.Equal(ClipboardUploadDisposition.Failed, failed.Disposition);
        Assert.Equal(ClipboardUploadFailureReason.RedisUnavailable, failed.FailureReason);
        Assert.Equal(ClipboardUploadDisposition.Uploaded, retry.Disposition);
        Assert.Equal(2, redisClient.Writes.Count);
    }

    [Fact]
    public async Task UploadAsyncReportsCancelledWithoutWriting()
    {
        var context = CreateContext(EnabledConfig());
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();

        var result = await context.Orchestrator.UploadAsync(
            Candidate("hello"),
            cancellationTokenSource.Token);

        Assert.Equal(ClipboardUploadDisposition.Failed, result.Disposition);
        Assert.Equal(ClipboardUploadFailureReason.Cancelled, result.FailureReason);
        Assert.Equal(5, result.TextByteLength);
        Assert.Empty(context.RedisClient.Writes);
        AssertStatus(
            context,
            AppStatusState.UploadFailed,
            failureReason: ClipboardUploadFailureReason.Cancelled,
            textByteLength: 5);
    }

    private static TestContext CreateContext(
        AppConfig? config,
        string? secret = "redis-secret",
        FakeRedisClipUploadClient? redisClient = null)
    {
        var statusSink = new RecordingStatusSink();
        redisClient ??= new FakeRedisClipUploadClient();

        var secretStore = new FakeSecretStore(secret);
        var orchestrator = new ClipboardUploadOrchestrator(
            new FakeAppConfigStore(config),
            new RedisConnectionOptionsFactory(secretStore),
            redisClient,
            new InMemoryClipboardUploadDeduplicationTracker(),
            new Sha256ClipHashProvider(),
            new FakeClipIdGenerator("clip-1"),
            new FakeClock(CreatedUtc),
            statusSink,
            sourceMachine: "machine-a");

        return new TestContext(orchestrator, redisClient, statusSink, secretStore);
    }

    private static AppConfig EnabledConfig(
        int maxTextBytes = AppConfigDefaults.MaxTextBytes,
        int historyLimit = AppConfigDefaults.HistoryLimit) => new()
        {
            SyncNamespace = "dev",
            RedisEndpoint = "example.redis.cache.windows.net:6380",
            MaxTextBytes = maxTextBytes,
            HistoryLimit = historyLimit,
            UploadEnabled = true
        };

    private static ClipboardTextCandidate Candidate(string text) => new(text, ObservedUtc);

    private static void AssertSkipped(
        ClipboardUploadResult result,
        ClipboardUploadSkipReason expectedReason,
        int expectedBytes)
    {
        Assert.Equal(ClipboardUploadDisposition.Skipped, result.Disposition);
        Assert.Null(result.ClipId);
        Assert.Equal(expectedBytes, result.TextByteLength);
        Assert.Equal(expectedReason, result.SkipReason);
        Assert.Null(result.FailureReason);
    }

    private static void AssertStatus(
        TestContext context,
        AppStatusState state,
        ClipboardUploadSkipReason? skipReason = null,
        ClipboardUploadFailureReason? failureReason = null,
        int? textByteLength = null)
    {
        var status = Assert.Single(context.StatusSink.Updates.TakeLast(1));
        Assert.Equal(state, status.State);
        Assert.Equal(skipReason, status.SkipReason);
        Assert.Equal(failureReason, status.FailureReason);
        Assert.Equal(textByteLength, status.TextByteLength);
        Assert.DoesNotContain("hello", status.ToDisplayText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("redis-secret", status.ToDisplayText(), StringComparison.OrdinalIgnoreCase);
    }

    private sealed record TestContext(
        ClipboardUploadOrchestrator Orchestrator,
        FakeRedisClipUploadClient RedisClient,
        RecordingStatusSink StatusSink,
        FakeSecretStore SecretStore);

    private sealed class FakeAppConfigStore : IAppConfigStore
    {
        private readonly AppConfig? _config;

        public FakeAppConfigStore(AppConfig? config)
        {
            _config = config;
        }

        public ValueTask<AppConfig?> LoadAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(_config);
        }

        public ValueTask SaveAsync(AppConfig config, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeSecretStore : ISecretStore
    {
        private readonly string? _secret;

        public FakeSecretStore(string? secret)
        {
            _secret = secret;
        }

        public int GetCalls { get; private set; }

        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
        {
            GetCalls++;
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(_secret);
        }

        public ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeRedisClipUploadClient : IRedisClipUploadClient
    {
        public List<RedisWriteCall> Writes { get; } = [];

        public Queue<Exception> Exceptions { get; } = new();

        public Task WriteAsync(
            ClipRecord record,
            RedisConnectionOptions connectionOptions,
            RedisClipWriteOptions writeOptions,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Writes.Add(new RedisWriteCall(record, connectionOptions, writeOptions));

            if (Exceptions.Count > 0)
            {
                throw Exceptions.Dequeue();
            }

            return Task.CompletedTask;
        }
    }

    private sealed record RedisWriteCall(
        ClipRecord Record,
        RedisConnectionOptions ConnectionOptions,
        RedisClipWriteOptions WriteOptions);

    private sealed class RecordingStatusSink : IAppStatusUpdateSink
    {
        public List<SafeStatusUpdate> Updates { get; } = [];

        public void Report(SafeStatusUpdate update)
        {
            Updates.Add(update);
        }
    }

    private sealed class FakeClock : IClock
    {
        public FakeClock(DateTimeOffset utcNow)
        {
            UtcNow = utcNow;
        }

        public DateTimeOffset UtcNow { get; }
    }

    private sealed class FakeClipIdGenerator : IClipIdGenerator
    {
        private readonly string _clipId;

        public FakeClipIdGenerator(string clipId)
        {
            _clipId = clipId;
        }

        public string NewClipId(DateTimeOffset createdUtc) => _clipId;
    }
}
