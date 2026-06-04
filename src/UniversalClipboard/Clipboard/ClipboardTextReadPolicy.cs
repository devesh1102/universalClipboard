namespace UniversalClipboard.Clipboard;

public static class ClipboardTextReadPolicy
{
    public static ClipboardReadResult FromPlainTextFormat(
        bool hasPlainTextFormat,
        string? text,
        DateTimeOffset observedUtc)
    {
        if (!hasPlainTextFormat)
        {
            return ClipboardReadResult.Skipped(ClipboardReadSkipReason.NoTextFormat);
        }

        return string.IsNullOrWhiteSpace(text)
            ? ClipboardReadResult.Skipped(ClipboardReadSkipReason.EmptyText)
            : ClipboardReadResult.FromText(new ClipboardTextCandidate(text, observedUtc));
    }
}
