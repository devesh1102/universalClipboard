namespace UniversalClipboard.Uploads;

public enum ClipboardUploadDisposition
{
    Uploaded,
    Skipped,
    Failed
}

public enum ClipboardUploadSkipReason
{
    AppPaused,
    NotConfigured,
    MissingSecret,
    UploadDisabled,
    EmptyText,
    TooLarge,
    Duplicate
}

public enum ClipboardUploadFailureReason
{
    RedisUnavailable,
    Cancelled,
    Unknown
}

public sealed record ClipboardUploadResult(
    ClipboardUploadDisposition Disposition,
    string? ClipId = null,
    int? TextByteLength = null,
    ClipboardUploadSkipReason? SkipReason = null,
    ClipboardUploadFailureReason? FailureReason = null)
{
    public static ClipboardUploadResult Uploaded(string clipId, int textByteLength)
    {
        if (string.IsNullOrWhiteSpace(clipId))
        {
            throw new ArgumentException("Clip id is required.", nameof(clipId));
        }

        ValidateTextByteLength(textByteLength);

        return new ClipboardUploadResult(
            ClipboardUploadDisposition.Uploaded,
            ClipId: clipId,
            TextByteLength: textByteLength);
    }

    public static ClipboardUploadResult Skipped(
        ClipboardUploadSkipReason reason,
        int? textByteLength = null)
    {
        ValidateTextByteLength(textByteLength);

        return new ClipboardUploadResult(
            ClipboardUploadDisposition.Skipped,
            TextByteLength: textByteLength,
            SkipReason: reason);
    }

    public static ClipboardUploadResult Failed(
        ClipboardUploadFailureReason reason,
        int? textByteLength = null)
    {
        ValidateTextByteLength(textByteLength);

        return new ClipboardUploadResult(
            ClipboardUploadDisposition.Failed,
            TextByteLength: textByteLength,
            FailureReason: reason);
    }

    private static void ValidateTextByteLength(int? textByteLength)
    {
        if (textByteLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(textByteLength), "Text byte length cannot be negative.");
        }
    }
}
