namespace UniversalClipboard.Pasting;

public enum ClipboardPasteReadDisposition
{
    Found,
    Skipped,
    Failed
}

public enum ClipboardPasteSkipReason
{
    NotConfigured,
    MissingSecret,
    NoClip,
    InvalidClip
}

public enum ClipboardPasteFailureReason
{
    RedisUnavailable,
    Cancelled,
    Unknown
}

public sealed class ClipboardPasteResult
{
    private ClipboardPasteResult(
        ClipboardPasteReadDisposition disposition,
        string? text,
        int? textByteLength,
        ClipboardPasteSkipReason? skipReason,
        ClipboardPasteFailureReason? failureReason,
        string? redisEndpoint)
    {
        Text = text;
        TextByteLength = textByteLength;
        Disposition = disposition;
        SkipReason = skipReason;
        FailureReason = failureReason;
        RedisEndpoint = redisEndpoint;
    }

    public ClipboardPasteReadDisposition Disposition { get; }

    public string? Text { get; }

    public int? TextByteLength { get; }

    public ClipboardPasteSkipReason? SkipReason { get; }

    public ClipboardPasteFailureReason? FailureReason { get; }

    public string? RedisEndpoint { get; }

    public bool HasText => Disposition == ClipboardPasteReadDisposition.Found && Text is not null;

    public static ClipboardPasteResult Found(string text, int textByteLength, string redisEndpoint)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new ClipboardPasteResult(
            ClipboardPasteReadDisposition.Found,
            text,
            textByteLength,
            skipReason: null,
            failureReason: null,
            redisEndpoint);
    }

    public static ClipboardPasteResult Skipped(
        ClipboardPasteSkipReason reason,
        string? redisEndpoint = null)
        => new(
            ClipboardPasteReadDisposition.Skipped,
            text: null,
            textByteLength: null,
            reason,
            failureReason: null,
            redisEndpoint);

    public static ClipboardPasteResult Failed(
        ClipboardPasteFailureReason reason,
        string? redisEndpoint = null)
        => new(
            ClipboardPasteReadDisposition.Failed,
            text: null,
            textByteLength: null,
            skipReason: null,
            reason,
            redisEndpoint);

    public override string ToString()
        => $"{Disposition}; bytes={TextByteLength?.ToString() ?? "n/a"}; skip={SkipReason}; failure={FailureReason}";
}
