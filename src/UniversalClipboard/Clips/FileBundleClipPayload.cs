namespace UniversalClipboard.Clips;

public sealed record FileBundleClipPayload
{
    public string BlobName { get; init; } = string.Empty;

    public long TotalByteLength { get; init; }

    public int FileCount { get; init; }

    public string Sha256 { get; init; } = string.Empty;

    public IReadOnlyList<FileBundleEntry> Files { get; init; } = [];
}

public sealed record FileBundleEntry
{
    public string RelativePath { get; init; } = string.Empty;

    public long ByteLength { get; init; }

    public string Sha256 { get; init; } = string.Empty;
}
