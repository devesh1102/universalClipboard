namespace UniversalClipboard.Clipboard;

public sealed record ClipboardFileBundleCandidate
{
    public ClipboardFileBundleCandidate(
        IReadOnlyList<ClipboardFileEntry> files,
        DateTimeOffset observedUtc)
    {
        ArgumentNullException.ThrowIfNull(files);
        Files = files.ToArray();
        ObservedUtc = observedUtc;
    }

    public IReadOnlyList<ClipboardFileEntry> Files { get; }

    public DateTimeOffset ObservedUtc { get; }

    public int FileCount => Files.Count;

    public long TotalByteLength => Files.Sum(static file => file.ByteLength);
}

public sealed record ClipboardFileEntry(
    string FullPath,
    string RelativePath,
    long ByteLength);
