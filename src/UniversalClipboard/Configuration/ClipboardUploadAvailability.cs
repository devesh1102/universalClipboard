using UniversalClipboard.Status;
using UniversalClipboard.Uploads;

namespace UniversalClipboard.Configuration;

internal sealed record ClipboardUploadAvailability(
    AppStatusState StatusState,
    ClipboardUploadSkipReason? SkipReason,
    string? RedisEndpoint,
    bool CanReadFromRedis)
{
    public bool CanUpload => StatusState == AppStatusState.Ready;

    public bool ShouldMonitorClipboard => CanUpload;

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
                CanReadFromRedis: false);
        }

        var validation = config.Validate();
        if (!validation.IsValid)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.NotConfigured,
                ClipboardUploadSkipReason.NotConfigured,
                config.RedisEndpoint,
                CanReadFromRedis: false);
        }

        if (!hasRedisAccessKey)
        {
            return new ClipboardUploadAvailability(
                config.UploadEnabled ? AppStatusState.NotConfigured : AppStatusState.Paused,
                config.UploadEnabled ? ClipboardUploadSkipReason.MissingSecret : ClipboardUploadSkipReason.AppPaused,
                config.RedisEndpoint,
                CanReadFromRedis: false);
        }

        if (!config.UploadEnabled)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.Paused,
                ClipboardUploadSkipReason.AppPaused,
                config.RedisEndpoint,
                CanReadFromRedis: true);
        }

        return new ClipboardUploadAvailability(
            AppStatusState.Ready,
            SkipReason: null,
            config.RedisEndpoint,
            CanReadFromRedis: true);
    }
}
