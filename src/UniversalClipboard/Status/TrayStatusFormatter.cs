using UniversalClipboard.Uploads;

namespace UniversalClipboard.Status;

public static class TrayStatusFormatter
{
    private const int NotifyIconTextMaxLength = 63;

    public static string FormatPopupText(SafeStatusUpdate status)
    {
        ArgumentNullException.ThrowIfNull(status);

        var lines = new List<string>
        {
            $"Status: {StatusLabel(status.State)}"
        };

        var configuration = ConfigurationLabel(status);
        if (configuration is not null)
        {
            lines.Add($"Configuration: {configuration}");
        }

        if (status.TextByteLength is not null)
        {
            lines.Add($"Clipboard text size: {status.TextByteLength.Value} bytes");
        }

        if (status.SkipReason is not null)
        {
            lines.Add($"Skip reason: {SkipReasonLabel(status.SkipReason.Value)}");
        }

        if (status.FailureReason is not null)
        {
            lines.Add($"Error: {FailureReasonLabel(status.FailureReason.Value)}");
        }

        var safeEndpoint = SafeRedisEndpoint(status);
        if (safeEndpoint is not null)
        {
            lines.Add($"Redis endpoint: {safeEndpoint}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static string FormatMenuText(SafeStatusUpdate status)
    {
        ArgumentNullException.ThrowIfNull(status);

        return $"Status: {CompactStatus(status)}";
    }

    public static string FormatNotifyIconText(SafeStatusUpdate status)
    {
        ArgumentNullException.ThrowIfNull(status);

        return Truncate(
            $"{UniversalClipboard.ApplicationMetadata.DisplayName}: {CompactStatus(status)}",
            NotifyIconTextMaxLength);
    }

    private static string CompactStatus(SafeStatusUpdate status)
    {
        var label = StatusLabel(status.State);
        if (status.State is AppStatusState.Ready or AppStatusState.Paused)
        {
            return $"{label} (configured)";
        }

        if (status.SkipReason is not null)
        {
            return $"{label}: {SkipReasonLabel(status.SkipReason.Value)}";
        }

        if (status.FailureReason is not null)
        {
            return $"{label}: {FailureReasonLabel(status.FailureReason.Value)}";
        }

        return label;
    }

    private static string? ConfigurationLabel(SafeStatusUpdate status)
    {
        return status.State switch
        {
            AppStatusState.NotConfigured => "not configured",
            AppStatusState.Ready or AppStatusState.Paused => "configured",
            _ when !string.IsNullOrWhiteSpace(status.RedisEndpointHost) => "configured",
            _ => null
        };
    }

    private static string StatusLabel(AppStatusState state)
    {
        return state switch
        {
            AppStatusState.NotConfigured => "Not configured",
            AppStatusState.Paused => "Paused",
            AppStatusState.Connecting => "Connecting",
            AppStatusState.Ready => "Ready",
            AppStatusState.Uploading => "Uploading",
            AppStatusState.UploadSucceeded => "Upload succeeded",
            AppStatusState.UploadSkipped => "Upload skipped",
            AppStatusState.UploadFailed => "Upload failed",
            AppStatusState.Exiting => "Exiting",
            _ => state.ToString()
        };
    }

    private static string SkipReasonLabel(ClipboardUploadSkipReason reason)
    {
        return reason switch
        {
            ClipboardUploadSkipReason.AppPaused => "uploads paused",
            ClipboardUploadSkipReason.NotConfigured => "not configured",
            ClipboardUploadSkipReason.MissingSecret => "missing Redis access key",
            ClipboardUploadSkipReason.UploadDisabled => "uploads disabled",
            ClipboardUploadSkipReason.EmptyText => "empty text",
            ClipboardUploadSkipReason.TooLarge => "text too large",
            ClipboardUploadSkipReason.Duplicate => "duplicate text",
            _ => reason.ToString()
        };
    }

    private static string FailureReasonLabel(ClipboardUploadFailureReason reason)
    {
        return reason switch
        {
            ClipboardUploadFailureReason.RedisUnavailable => "Redis unavailable",
            ClipboardUploadFailureReason.Cancelled => "upload cancelled",
            ClipboardUploadFailureReason.Unknown => "unknown error",
            _ => reason.ToString()
        };
    }

    private static string? SafeRedisEndpoint(SafeStatusUpdate status)
    {
        if (string.IsNullOrWhiteSpace(status.RedisEndpointHost))
        {
            return null;
        }

        return status.RedisEndpointPort is > 0
            ? $"{status.RedisEndpointHost}:{status.RedisEndpointPort.Value}"
            : status.RedisEndpointHost;
    }

    private static string Truncate(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        return string.Concat(text.AsSpan(0, maxLength - 1), "…");
    }
}
