namespace UniversalClipboard.Uploads;

public sealed class InMemoryClipboardUploadDeduplicationTracker : IClipboardUploadDeduplicationTracker
{
    private readonly object _syncRoot = new();
    private string? _lastSuccessfulSha256Hex;

    public bool IsDuplicateHash(string sha256Hex)
    {
        ValidateHash(sha256Hex);

        lock (_syncRoot)
        {
            return string.Equals(_lastSuccessfulSha256Hex, sha256Hex, StringComparison.Ordinal);
        }
    }

    public void RecordSuccessfulUploadHash(string sha256Hex)
    {
        ValidateHash(sha256Hex);

        lock (_syncRoot)
        {
            _lastSuccessfulSha256Hex = sha256Hex;
        }
    }

    public void RecordUploadResult(string sha256Hex, ClipboardUploadResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.Disposition != ClipboardUploadDisposition.Uploaded)
        {
            return;
        }

        RecordSuccessfulUploadHash(sha256Hex);
    }

    private static void ValidateHash(string sha256Hex)
    {
        if (string.IsNullOrWhiteSpace(sha256Hex))
        {
            throw new ArgumentException("SHA-256 hash is required.", nameof(sha256Hex));
        }
    }
}
