namespace UniversalClipboard.Clipboard;

public enum ClipboardReadSkipReason
{
    NoTextFormat,
    EmptyText,
    ClipboardUnavailable
}

public sealed record ClipboardReadResult(ClipboardTextCandidate? Candidate, ClipboardReadSkipReason? SkipReason)
{
    public bool HasText => Candidate is not null;

    public static ClipboardReadResult FromText(ClipboardTextCandidate candidate) => new(candidate, null);

    public static ClipboardReadResult FromPlainText(string? text, DateTimeOffset observedUtc) =>
        ClipboardTextReadPolicy.FromPlainTextFormat(hasPlainTextFormat: true, text, observedUtc);

    public static ClipboardReadResult Skipped(ClipboardReadSkipReason reason) => new(null, reason);
}
