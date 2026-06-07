namespace UniversalClipboard.Clipboard;

public enum ClipboardFileReadSkipReason
{
    NoFileDropFormat,
    EmptyFileDropList,
    TooManyFiles,
    FileMissing,
    DirectoryNotSupported,
    InvalidFileName,
    TotalBytesExceeded,
    ClipboardUnavailable
}

public sealed record ClipboardFileReadResult(
    ClipboardFileBundleCandidate? Candidate,
    ClipboardFileReadSkipReason? SkipReason)
{
    public bool HasFiles => Candidate is not null;

    public static ClipboardFileReadResult FromFiles(ClipboardFileBundleCandidate candidate) =>
        new(candidate, null);

    public static ClipboardFileReadResult Skipped(ClipboardFileReadSkipReason reason) =>
        new(null, reason);
}
