using System.Security.Cryptography;

namespace UniversalClipboard.Images;

public sealed class ImageFileCache
{
    private readonly string _root;

    public ImageFileCache(string? root = null)
    {
        _root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniversalClipboard", "images");
    }

    public async Task<string> StoreAsync(ImageClip clip, byte[] bytes, CancellationToken cancellationToken)
    {
        if (!clip.IsValid(clip.Namespace, DateTimeOffset.UtcNow)
            || bytes.LongLength != clip.ByteLength
            || !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), clip.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Invalid image cache entry.");
        }

        var directory = Path.Combine(_root, clip.Id);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, clip.FileName);
        var temporaryPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, path, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        return path;
    }

    public void DeleteExpired(DateTimeOffset now)
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            try
            {
                if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _)
                    || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0
                    || Directory.GetLastWriteTimeUtc(directory) > now.UtcDateTime.AddDays(-7))
                {
                    continue;
                }

                foreach (var path in Directory.EnumerateFiles(directory))
                {
                    var extension = Path.GetExtension(path).ToLowerInvariant();
                    if (extension is ".png" or ".jpg" or ".jpeg" or ".tmp"
                        && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                    {
                        File.Delete(path);
                    }
                }

                Directory.Delete(directory, recursive: false);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
