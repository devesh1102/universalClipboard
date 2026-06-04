using UniversalClipboard.Pasting;
using Xunit;

namespace UniversalClipboard.Tests.Pasting;

public sealed class ClipboardHistoryCacheTests
{
    [Fact]
    public void ApplyRefreshResultStoresSuccessfulHistory()
    {
        var cache = new ClipboardHistoryCache();
        var result = ClipboardHistoryReadResult.Found(
            [new ClipboardHistoryItem("first", 5, DateTimeOffset.UnixEpoch)],
            "example.redis.cache.windows.net:6380");

        cache.ApplyRefreshResult(result);

        Assert.Same(result, cache.Snapshot());
    }

    [Fact]
    public void ApplyRefreshResultClearsCacheWhenRedisHasNoClips()
    {
        var cache = new ClipboardHistoryCache();
        cache.ApplyRefreshResult(ClipboardHistoryReadResult.Found(
            [new ClipboardHistoryItem("first", 5, DateTimeOffset.UnixEpoch)],
            "example.redis.cache.windows.net:6380"));

        cache.ApplyRefreshResult(ClipboardHistoryReadResult.Skipped(ClipboardPasteSkipReason.NoClip));

        Assert.Null(cache.Snapshot());
    }

    [Fact]
    public void ApplyRefreshResultKeepsCacheWhenRefreshFails()
    {
        var cache = new ClipboardHistoryCache();
        var cached = ClipboardHistoryReadResult.Found(
            [new ClipboardHistoryItem("first", 5, DateTimeOffset.UnixEpoch)],
            "example.redis.cache.windows.net:6380");
        cache.ApplyRefreshResult(cached);

        cache.ApplyRefreshResult(ClipboardHistoryReadResult.Failed(ClipboardPasteFailureReason.RedisUnavailable));

        Assert.Same(cached, cache.Snapshot());
    }
}
