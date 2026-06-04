using UniversalClipboard.Status;
using UniversalClipboard.Uploads;
using Xunit;

namespace UniversalClipboard.Tests.Status;

public sealed class TrayStatusFormatterTests
{
    [Fact]
    public void PopupTextShowsNotConfiguredState()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.NotConfigured,
            DateTimeOffset.UnixEpoch);

        var text = TrayStatusFormatter.FormatPopupText(status);

        Assert.Contains("Status: Not configured", text);
        Assert.Contains("Configuration: not configured", text);
    }

    [Theory]
    [InlineData(AppStatusState.Paused, "Status: Paused")]
    [InlineData(AppStatusState.Ready, "Status: Ready")]
    public void PopupTextShowsConfiguredState(AppStatusState state, string expectedStatus)
    {
        var status = SafeStatusUpdate.ForState(
            state,
            DateTimeOffset.UnixEpoch,
            redisEndpoint: "example.redis.cache.windows.net:6380,password=super-secret");

        var text = TrayStatusFormatter.FormatPopupText(status);

        Assert.Contains(expectedStatus, text);
        Assert.Contains("Configuration: configured", text);
        Assert.Contains("Redis endpoint: example.redis.cache.windows.net:6380", text);
        Assert.DoesNotContain("super-secret", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PopupTextShowsUploadStatusWithOnlySafeMetadata()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            DateTimeOffset.UnixEpoch,
            textByteLength: 42,
            failureReason: ClipboardUploadFailureReason.RedisUnavailable,
            redisEndpoint: "password=super-secret,example.redis.cache.windows.net:6380");

        var text = TrayStatusFormatter.FormatPopupText(status);

        Assert.Contains("Status: Upload failed", text);
        Assert.Contains("Configuration: configured", text);
        Assert.Contains("Clipboard text size: 42 bytes", text);
        Assert.Contains("Error: Redis unavailable", text);
        Assert.Contains("Redis endpoint: example.redis.cache.windows.net:6380", text);
        Assert.DoesNotContain("super-secret", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PopupTextDoesNotShowRedisSortedSetKey()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            DateTimeOffset.UnixEpoch,
            failureReason: ClipboardUploadFailureReason.RedisUnavailable,
            redisEndpoint: "uc:tenant-secret:clips");

        var text = TrayStatusFormatter.FormatPopupText(status);

        Assert.DoesNotContain("Redis endpoint:", text);
        Assert.DoesNotContain("uc:tenant-secret:clips", text);
        Assert.DoesNotContain("tenant-secret", text);
    }

    [Fact]
    public void MenuTextShowsReadyAndConfigured()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.Ready,
            DateTimeOffset.UnixEpoch,
            redisEndpoint: "example.redis.cache.windows.net:6380");

        var text = TrayStatusFormatter.FormatMenuText(status);

        Assert.Equal("Status: Ready (configured)", text);
    }

    [Fact]
    public void MenuTextShowsSkippedReason()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadSkipped,
            DateTimeOffset.UnixEpoch,
            textByteLength: 3,
            skipReason: ClipboardUploadSkipReason.Duplicate);

        var text = TrayStatusFormatter.FormatMenuText(status);

        Assert.Equal("Status: Upload skipped: duplicate text", text);
    }

    [Fact]
    public void NotifyIconTextIsShortAndDoesNotExposeEndpointSecrets()
    {
        var status = SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            DateTimeOffset.UnixEpoch,
            failureReason: ClipboardUploadFailureReason.RedisUnavailable,
            redisEndpoint: "example.redis.cache.windows.net:6380,password=super-secret");

        var text = TrayStatusFormatter.FormatNotifyIconText(status);

        Assert.True(text.Length <= 63);
        Assert.Contains("UniversalClipboard: Upload failed: Redis unavailable", text);
        Assert.DoesNotContain("example.redis.cache.windows.net", text);
        Assert.DoesNotContain("super-secret", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }
}
