using UniversalClipboard.Status;
using UniversalClipboard.Uploads;

namespace UniversalClipboard.Configuration;

internal sealed record ClipboardUploadAvailability(
    AppStatusState StatusState,
    ClipboardUploadSkipReason? SkipReason,
    string? RedisEndpoint,
    bool CanReadFromRedis,
    bool SystemClipboardSyncEnabled,
    int SystemClipboardSyncIntervalSeconds)
{
    public bool CanUpload => StatusState == AppStatusState.Ready;

    public bool CanSyncSystemClipboard => SystemClipboardSyncEnabled && CanReadFromRedis;

    public bool ShouldMonitorClipboard => CanUpload || CanSyncSystemClipboard;

    public static ClipboardUploadAvailability Evaluate(
        AppConfig? config,
        bool hasRedisAccessKey)
    {
        if (config is null)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.NotConfigured,
                ClipboardUploadSkipReason.NotConfigured,
                RedisEndpoint: null,
                CanReadFromRedis: false,
                SystemClipboardSyncEnabled: AppConfigDefaults.SystemClipboardSyncEnabled,
                SystemClipboardSyncIntervalSeconds: NormalizeSystemClipboardSyncIntervalSeconds(config));
        }

        var intervalSeconds = NormalizeSystemClipboardSyncIntervalSeconds(config);
        var validation = config.Validate();
        if (!validation.IsValid)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.NotConfigured,
                ClipboardUploadSkipReason.NotConfigured,
                config.RedisEndpoint,
                CanReadFromRedis: false,
                config.SystemClipboardSyncEnabled,
                intervalSeconds);
        }

        var hasRedisReadConfiguration = HasRedisReadConfiguration(config);
        if (!hasRedisReadConfiguration)
        {
            var needsRedisReadConfiguration = config.UploadEnabled || config.SystemClipboardSyncEnabled;
            return new ClipboardUploadAvailability(
                needsRedisReadConfiguration ? AppStatusState.NotConfigured : AppStatusState.Paused,
                needsRedisReadConfiguration
                    ? ClipboardUploadSkipReason.NotConfigured
                    : ClipboardUploadSkipReason.AppPaused,
                config.RedisEndpoint,
                CanReadFromRedis: false,
                config.SystemClipboardSyncEnabled,
                intervalSeconds);
        }

        if (!hasRedisAccessKey)
        {
            var needsRedisAccessKey = config.UploadEnabled || config.SystemClipboardSyncEnabled;
            return new ClipboardUploadAvailability(
                needsRedisAccessKey ? AppStatusState.NotConfigured : AppStatusState.Paused,
                needsRedisAccessKey
                    ? ClipboardUploadSkipReason.MissingSecret
                    : ClipboardUploadSkipReason.AppPaused,
                config.RedisEndpoint,
                CanReadFromRedis: false,
                config.SystemClipboardSyncEnabled,
                intervalSeconds);
        }

        if (!config.UploadEnabled)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.Paused,
                ClipboardUploadSkipReason.AppPaused,
                config.RedisEndpoint,
                CanReadFromRedis: true,
                config.SystemClipboardSyncEnabled,
                intervalSeconds);
        }

        return new ClipboardUploadAvailability(
            AppStatusState.Ready,
            SkipReason: null,
            config.RedisEndpoint,
            CanReadFromRedis: true,
            config.SystemClipboardSyncEnabled,
            intervalSeconds);
    }

    private static bool HasRedisReadConfiguration(AppConfig config)
        => !string.IsNullOrWhiteSpace(config.SyncNamespace)
            && !string.IsNullOrWhiteSpace(config.RedisEndpoint);

    private static int NormalizeSystemClipboardSyncIntervalSeconds(AppConfig? config)
    {
        var intervalSeconds = config?.SystemClipboardSyncIntervalSeconds
            ?? AppConfigDefaults.SystemClipboardSyncIntervalSeconds;
        return intervalSeconds is >= AppConfigDefaults.MinSystemClipboardSyncIntervalSeconds
            and <= AppConfigDefaults.MaxSystemClipboardSyncIntervalSeconds
                ? intervalSeconds
                : AppConfigDefaults.SystemClipboardSyncIntervalSeconds;
    }
}
