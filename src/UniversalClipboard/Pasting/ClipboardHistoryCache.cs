namespace UniversalClipboard.Pasting;

public sealed class ClipboardHistoryCache
{
    private readonly object _gate = new();
    private ClipboardHistoryReadResult? _snapshot;

    public ClipboardHistoryReadResult? Snapshot()
    {
        lock (_gate)
        {
            return _snapshot;
        }
    }

    public void ApplyRefreshResult(ClipboardHistoryReadResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        lock (_gate)
        {
            if (result.HasItems)
            {
                _snapshot = result;
                return;
            }

            if (ShouldClear(result))
            {
                _snapshot = null;
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _snapshot = null;
        }
    }

    private static bool ShouldClear(ClipboardHistoryReadResult result)
        => result.Disposition == ClipboardPasteReadDisposition.Skipped
            && result.SkipReason is ClipboardPasteSkipReason.NotConfigured
                or ClipboardPasteSkipReason.MissingSecret
                or ClipboardPasteSkipReason.NoClip
                or ClipboardPasteSkipReason.InvalidClip;
}
