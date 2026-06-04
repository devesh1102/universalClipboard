using UniversalClipboard.Uploads;

namespace UniversalClipboard.Status;

public sealed class SafeStatusUpdate
{
    private SafeStatusUpdate(
        AppStatusState state,
        DateTimeOffset occurredUtc,
        int? textByteLength,
        ClipboardUploadSkipReason? skipReason,
        ClipboardUploadFailureReason? failureReason,
        SafeRedisEndpointInfo? redisEndpoint)
    {
        if (textByteLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(textByteLength), "Text byte length cannot be negative.");
        }

        State = state;
        OccurredUtc = occurredUtc;
        TextByteLength = textByteLength;
        SkipReason = skipReason;
        FailureReason = failureReason;
        RedisEndpointHost = redisEndpoint?.Host;
        RedisEndpointPort = redisEndpoint?.Port;
    }

    public AppStatusState State { get; }

    public DateTimeOffset OccurredUtc { get; }

    public int? TextByteLength { get; }

    public ClipboardUploadSkipReason? SkipReason { get; }

    public ClipboardUploadFailureReason? FailureReason { get; }

    public string? RedisEndpointHost { get; }

    public int? RedisEndpointPort { get; }

    public static SafeStatusUpdate ForState(
        AppStatusState state,
        DateTimeOffset occurredUtc,
        int? textByteLength = null,
        ClipboardUploadSkipReason? skipReason = null,
        ClipboardUploadFailureReason? failureReason = null,
        string? redisEndpoint = null)
    {
        return new SafeStatusUpdate(
            state,
            occurredUtc,
            textByteLength,
            skipReason,
            failureReason,
            SafeRedisEndpoint.FromEndpoint(redisEndpoint));
    }

    public string ToDisplayText()
    {
        var parts = new List<string> { StatusSummary() };

        if (TextByteLength is not null)
        {
            parts.Add($"{TextByteLength.Value} bytes");
        }

        if (SkipReason is not null)
        {
            parts.Add($"skip: {SkipReason}");
        }

        if (FailureReason is not null)
        {
            parts.Add($"failure: {FailureReason}");
        }

        if (!string.IsNullOrWhiteSpace(RedisEndpointHost))
        {
            var safeEndpoint = RedisEndpointPort is > 0
                ? $"{RedisEndpointHost}:{RedisEndpointPort.Value}"
                : RedisEndpointHost;
            parts.Add($"redis: {safeEndpoint}");
        }

        return string.Join("; ", parts);
    }

    private string StatusSummary()
    {
        return State switch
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
            _ => State.ToString()
        };
    }
}
