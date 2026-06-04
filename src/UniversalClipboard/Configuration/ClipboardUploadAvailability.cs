using UniversalClipboard.Status;
using UniversalClipboard.Uploads;

namespace UniversalClipboard.Configuration;

internal sealed record ClipboardUploadAvailability(
    AppStatusState StatusState,
    ClipboardUploadSkipReason? SkipReason,
    string? RedisEndpoint)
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
                RedisEndpoint: null);
        }

        var validation = config.Validate();
        if (!validation.IsValid)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.NotConfigured,
                ClipboardUploadSkipReason.NotConfigured,
                config.RedisEndpoint);
        }

        if (!config.UploadEnabled)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.Paused,
                ClipboardUploadSkipReason.AppPaused,
                config.RedisEndpoint);
        }

        if (!hasRedisAccessKey)
        {
            return new ClipboardUploadAvailability(
                AppStatusState.NotConfigured,
                ClipboardUploadSkipReason.MissingSecret,
                config.RedisEndpoint);
        }

        return new ClipboardUploadAvailability(
            AppStatusState.Ready,
            SkipReason: null,
            config.RedisEndpoint);
    }
}
