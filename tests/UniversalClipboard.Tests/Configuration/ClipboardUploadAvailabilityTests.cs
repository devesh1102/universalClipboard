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
            hasRedisAccessKey: true);

        AssertAvailability(
            availability,
            AppStatusState.Paused,
            ClipboardUploadSkipReason.AppPaused,
            canUpload: false,
            canReadFromRedis: true);
    }

    [Fact]
    public void EvaluateReturnsPausedWithoutReadWhenUploadIsDisabledAndSecretIsMissing()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            EnabledConfig() with { UploadEnabled = false },
            hasRedisAccessKey: false);

        AssertAvailability(
            availability,
            AppStatusState.Paused,
            ClipboardUploadSkipReason.AppPaused,
            canUpload: false,
            canReadFromRedis: false);
    }

    [Fact]
    public void EvaluateReturnsNotConfiguredWhenSystemClipboardSyncIsEnabledWithoutRedisConfig()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            new AppConfig { SystemClipboardSyncEnabled = true },
            hasRedisAccessKey: false);

        AssertAvailability(
            availability,
            AppStatusState.NotConfigured,
            ClipboardUploadSkipReason.NotConfigured,
            canUpload: false,
            canReadFromRedis: false,
            systemClipboardSyncEnabled: true);
        Assert.False(availability.CanSyncSystemClipboard);
        Assert.Equal(
            AppConfigDefaults.SystemClipboardSyncIntervalSeconds,
            availability.SystemClipboardSyncIntervalSeconds);
    }

    [Fact]
    public void EvaluateCanMonitorClipboardForSystemClipboardSyncWhenUploadsArePaused()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            EnabledConfig() with
            {
                UploadEnabled = false,
                SystemClipboardSyncEnabled = true,
                SystemClipboardSyncIntervalSeconds = 10
            },
            hasRedisAccessKey: true);

        AssertAvailability(
            availability,
            AppStatusState.Paused,
            ClipboardUploadSkipReason.AppPaused,
            canUpload: false,
            canReadFromRedis: true,
            systemClipboardSyncEnabled: true,
            systemClipboardSyncIntervalSeconds: 10,
            shouldMonitorClipboard: true);
        Assert.True(availability.CanSyncSystemClipboard);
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
            canUpload: true,
            canReadFromRedis: true);
        Assert.True(availability.ShouldMonitorClipboard);
    }

    [Fact]
    public void EvaluateReturnsNotConfiguredForInvalidConfig()
    {
        var availability = ClipboardUploadAvailability.Evaluate(
            new AppConfig
            {
                UploadEnabled = true,
                SystemClipboardSyncIntervalSeconds = 0
            },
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
        bool canUpload,
        bool? canReadFromRedis = null,
        bool systemClipboardSyncEnabled = false,
        int? systemClipboardSyncIntervalSeconds = null,
        bool? shouldMonitorClipboard = null)
    {
        Assert.Equal(expectedState, availability.StatusState);
        Assert.Equal(expectedSkipReason, availability.SkipReason);
        Assert.Equal(canUpload, availability.CanUpload);
        Assert.Equal(canReadFromRedis ?? canUpload, availability.CanReadFromRedis);
        Assert.Equal(systemClipboardSyncEnabled, availability.SystemClipboardSyncEnabled);
        Assert.Equal(
            systemClipboardSyncIntervalSeconds ?? AppConfigDefaults.SystemClipboardSyncIntervalSeconds,
            availability.SystemClipboardSyncIntervalSeconds);
        Assert.Equal(shouldMonitorClipboard ?? canUpload, availability.ShouldMonitorClipboard);
    }
}
