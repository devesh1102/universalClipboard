namespace UniversalClipboard.Images;

public sealed record ImageClip
{
    public string Id { get; init; } = string.Empty;
    public string Namespace { get; init; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset ExpiresUtc { get; init; }
    public string BlobName { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long ByteLength { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public bool IsFile { get; init; }

    public bool IsValid(string syncNamespace, DateTimeOffset now)
    {
        return Guid.TryParseExact(Id, "N", out _)
            && string.Equals(Namespace, syncNamespace, StringComparison.Ordinal)
            && BlobName == $"images/{syncNamespace}/{Id}"
            && ExpiresUtc > now
            && CreatedUtc <= ExpiresUtc
            && ByteLength is > 0 and <= 50 * 1024 * 1024
            && Width > 0 && Height > 0 && (long)Width * Height <= 32_000_000
            && Sha256 is { Length: 64 } && Sha256.All(char.IsAsciiHexDigit)
            && IsSafeImageName(FileName, ContentType);
    }

    public static bool IsSafeImageName(string name, string contentType)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 ||
            name != Path.GetFileName(name) ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        return (Path.GetExtension(name).ToLowerInvariant(), contentType) switch
        {
            (".png", "image/png") => true,
            (".jpg" or ".jpeg", "image/jpeg") => true,
            _ => false
        };
    }
}
