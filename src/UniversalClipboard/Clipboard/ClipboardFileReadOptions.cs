namespace UniversalClipboard.Clipboard;

public sealed record ClipboardFileReadOptions
{
    public const int DefaultMaxFileCount = 10;
    public const long DefaultMaxTotalBytes = 25L * 1024 * 1024;

    public ClipboardFileReadOptions(
        int maxFileCount = DefaultMaxFileCount,
        long maxTotalBytes = DefaultMaxTotalBytes)
    {
        if (maxFileCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFileCount), "Maximum file count must be positive.");
        }

        if (maxTotalBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTotalBytes), "Maximum file bundle size must be positive.");
        }

        MaxFileCount = maxFileCount;
        MaxTotalBytes = maxTotalBytes;
    }

    public int MaxFileCount { get; }

    public long MaxTotalBytes { get; }
}
