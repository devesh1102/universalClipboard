using UniversalClipboard.Configuration;
using UniversalClipboard.Status;
using UniversalClipboard.Uploads;
using Xunit;

namespace UniversalClipboard.Tests.Configuration;

public sealed class ClipboardUploadAvailabilityTests
{
    [Fact]
    public void EvaluateReturnsNotConfiguredWhenConfigIsMissing()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            config: null,
            hasRedisAccessKey: false);

        AssertAvailability(
            availability,
            AppStatusState.NotConfigured,
            ClipboardUploadSkipReason.NotConfigured,
            canUpload: false);
    }

    [Fact]
    public void EvaluateReturnsNotConfiguredWhenEnabledConfigHasNoSecret()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            EnabledConfig(),
            hasRedisAccessKey: false);

        AssertAvailability(
            availability,
            AppStatusState.NotConfigured,
            ClipboardUploadSkipReason.MissingSecret,
            canUpload: false);
        Assert.Equal("example.redis.cache.windows.net:6380", availability.RedisEndpoint);
    }

    [Fact]
    public void EvaluateReturnsPausedWhenUploadIsDisabled()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            EnabledConfig() with { UploadEnabled = false },
            hasRedisAccessKey: false);

        AssertAvailability(
            availability,
            AppStatusState.Paused,
            ClipboardUploadSkipReason.AppPaused,
            canUpload: false);
    }

    [Fact]
    public void EvaluateReturnsReadyOnlyWhenConfigSecretAndConsentExist()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            EnabledConfig(),
            hasRedisAccessKey: true);

        AssertAvailability(
            availability,
            AppStatusState.Ready,
            expectedSkipReason: null,
            canUpload: true);
        Assert.True(availability.ShouldMonitorClipboard);
    }

    [Fact]
    public void EvaluateReturnsNotConfiguredForInvalidConfig()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            new AppConfig { UploadEnabled = true },
            hasRedisAccessKey: true);

        AssertAvailability(
            availability,
            AppStatusState.NotConfigured,
            ClipboardUploadSkipReason.NotConfigured,
            canUpload: false);
    }

    private static AppConfig EnabledConfig() => new()
    {
        SyncNamespace = "dev",
        RedisEndpoint = "example.redis.cache.windows.net:6380",
        UploadEnabled = true
    };

    private static void AssertAvailability(
        ClipboardUploadAvailability availability,
        AppStatusState expectedState,
        ClipboardUploadSkipReason? expectedSkipReason,
        bool canUpload)
    {
        Assert.Equal(expectedState, availability.StatusState);
        Assert.Equal(expectedSkipReason, availability.SkipReason);
        Assert.Equal(canUpload, availability.CanUpload);
        Assert.Equal(canUpload, availability.ShouldMonitorClipboard);
    }
}
