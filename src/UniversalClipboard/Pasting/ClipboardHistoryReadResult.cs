using UniversalClipboard.Images;

namespace UniversalClipboard.Pasting;

public sealed record ClipboardHistoryItem(
    string Text,
    int TextByteLength,
    DateTimeOffset CreatedUtc)
{
    public ImageClip? Image { get; init; }

    public static ClipboardHistoryItem FromImage(ImageClip clip)
        => new(string.Empty, 0, clip.CreatedUtc) { Image = clip };
}

public sealed class ClipboardHistoryReadResult
{
    private ClipboardHistoryReadResult(
        ClipboardPasteReadDisposition disposition,
        IReadOnlyList<ClipboardHistoryItem> items,
        ClipboardPasteSkipReason? skipReason,
        ClipboardPasteFailureReason? failureReason,
        string? redisEndpoint)
    {
        Disposition = disposition;
        Items = items;
        SkipReason = skipReason;
        FailureReason = failureReason;
        RedisEndpoint = redisEndpoint;
    }

    public ClipboardPasteReadDisposition Disposition { get; }

    public IReadOnlyList<ClipboardHistoryItem> Items { get; }

    public ClipboardPasteSkipReason? SkipReason { get; }

    public ClipboardPasteFailureReason? FailureReason { get; }

    public string? RedisEndpoint { get; }

    public bool ImageSyncUnavailable { get; private set; }

    public ClipboardHistoryReadResult WithImageSyncUnavailable()
    {
        ImageSyncUnavailable = true;
        return this;
    }

    public bool HasItems => Disposition == ClipboardPasteReadDisposition.Found && Items.Count > 0;

    public static ClipboardHistoryReadResult Found(
        IReadOnlyList<ClipboardHistoryItem> items,
        string redisEndpoint)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new ClipboardHistoryReadResult(
            ClipboardPasteReadDisposition.Found,
            items.ToArray(),
            skipReason: null,
            failureReason: null,
            redisEndpoint);
    }

    public static ClipboardHistoryReadResult Skipped(
        ClipboardPasteSkipReason reason,
        string? redisEndpoint = null)
        => new(
            ClipboardPasteReadDisposition.Skipped,
            [],
            reason,
            failureReason: null,
            redisEndpoint);

    public static ClipboardHistoryReadResult Failed(
        ClipboardPasteFailureReason reason,
        string? redisEndpoint = null)
        => new(
            ClipboardPasteReadDisposition.Failed,
            [],
            skipReason: null,
            reason,
            redisEndpoint);

    public override string ToString()
        => $"{Disposition}; count={Items.Count}; skip={SkipReason}; failure={FailureReason}";
}
