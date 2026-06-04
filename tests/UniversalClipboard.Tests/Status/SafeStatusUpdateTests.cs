using UniversalClipboard.Status;
using UniversalClipboard.Uploads;
using Xunit;

namespace UniversalClipboard.Tests.Status;

public sealed class SafeStatusUpdateTests
{
    [Fact]
    public void DisplayTextUsesOnlySafeMetadata()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            DateTimeOffset.UnixEpoch,
            textByteLength: 42,
            failureReason: ClipboardUploadFailureReason.RedisUnavailable,
            redisEndpoint: "example.redis.cache.windows.net:6380,password=super-secret");

        var text = status.ToDisplayText();

        Assert.Contains("Upload failed", text);
        Assert.Contains("42 bytes", text);
        Assert.Contains("example.redis.cache.windows.net", text);
        Assert.DoesNotContain("super-secret", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DisplayTextDoesNotLeakWhenSecretOptionPrecedesEndpoint()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            DateTimeOffset.UnixEpoch,
            failureReason: ClipboardUploadFailureReason.RedisUnavailable,
            redisEndpoint: "password=super-secret,example.redis.cache.windows.net:6380");

        var text = status.ToDisplayText();

        Assert.Contains("example.redis.cache.windows.net:6380", text);
        Assert.DoesNotContain("super-secret", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DisplayTextDoesNotLeakRedisUriUserInfo()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            DateTimeOffset.UnixEpoch,
            failureReason: ClipboardUploadFailureReason.RedisUnavailable,
            redisEndpoint: "rediss://user:super-secret@example.redis.cache.windows.net:6380");

        var text = status.ToDisplayText();

        Assert.Contains("example.redis.cache.windows.net:6380", text);
        Assert.DoesNotContain("super-secret", text);
        Assert.DoesNotContain("user", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DisplayTextDoesNotLeakRedisSortedSetKey()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            DateTimeOffset.UnixEpoch,
            failureReason: ClipboardUploadFailureReason.RedisUnavailable,
            redisEndpoint: "uc:tenant-secret:clips");

        var text = status.ToDisplayText();

        Assert.Null(status.RedisEndpointHost);
        Assert.DoesNotContain("uc:tenant-secret:clips", text);
        Assert.DoesNotContain("tenant-secret", text);
    }

    [Fact]
    public void DisplayTextIncludesSkipReasonWithoutClipboardContent()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadSkipped,
            DateTimeOffset.UnixEpoch,
            textByteLength: 3,
            skipReason: ClipboardUploadSkipReason.Duplicate);

        var text = status.ToDisplayText();

        Assert.Equal("Upload skipped; 3 bytes; skip: Duplicate", text);
    }
}
