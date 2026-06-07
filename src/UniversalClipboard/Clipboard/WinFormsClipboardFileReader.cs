using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

using FormsClipboard = System.Windows.Forms.Clipboard;

namespace UniversalClipboard.Clipboard;

public sealed class WinFormsClipboardFileReader
{
    internal const int DefaultMaxAttempts = 3;
    internal static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(20);

    private readonly IClipboardFileDropSource _fileDropSource;
    private readonly IClipboardFileSystem _fileSystem;
    private readonly ClipboardFileReadOptions _options;
    private readonly int _maxAttempts;
    private readonly TimeSpan _retryDelay;
    private readonly IClipboardRetryDelay _retryDelayStrategy;

    public WinFormsClipboardFileReader()
        : this(
            new WinFormsClipboardFileDropSource(),
            new PhysicalClipboardFileSystem(),
            new ClipboardFileReadOptions(),
            DefaultMaxAttempts,
            DefaultRetryDelay,
            new ThreadSleepClipboardRetryDelay())
    {
    }

    internal WinFormsClipboardFileReader(
        IClipboardFileDropSource fileDropSource,
        IClipboardFileSystem fileSystem,
        ClipboardFileReadOptions options,
        int maxAttempts,
        TimeSpan retryDelay,
        IClipboardRetryDelay retryDelayStrategy)
    {
        if (maxAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "Retry attempts must be positive.");
        }

        if (retryDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retryDelay), "Retry delay cannot be negative.");
        }

        _fileDropSource = fileDropSource ?? throw new ArgumentNullException(nameof(fileDropSource));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _maxAttempts = maxAttempts;
        _retryDelay = retryDelay;
        _retryDelayStrategy = retryDelayStrategy ?? throw new ArgumentNullException(nameof(retryDelayStrategy));
    }

    public ClipboardFileReadResult TryReadFiles(DateTimeOffset observedUtc)
    {
        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            try
            {
                return TryReadFilesOnce(observedUtc);
            }
            catch (ExternalException) when (attempt < _maxAttempts)
            {
                _retryDelayStrategy.Wait(_retryDelay);
            }
            catch (ExternalException)
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.ClipboardUnavailable);
            }
            catch (ThreadStateException)
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.ClipboardUnavailable);
            }
        }

        return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.ClipboardUnavailable);
    }

    private ClipboardFileReadResult TryReadFilesOnce(DateTimeOffset observedUtc)
    {
        if (!_fileDropSource.ContainsFileDropList())
        {
            return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.NoFileDropFormat);
        }

        var paths = _fileDropSource.GetFileDropList();
        if (paths.Count == 0)
        {
            return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.EmptyFileDropList);
        }

        if (paths.Count > _options.MaxFileCount)
        {
            return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.TooManyFiles);
        }

        var entries = new List<ClipboardFileEntry>(paths.Count);
        var usedRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.FileMissing);
            }

            if (_fileSystem.DirectoryExists(path))
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.DirectoryNotSupported);
            }

            if (!_fileSystem.FileExists(path))
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.FileMissing);
            }

            var relativePath = CreateUniqueRelativePath(path, usedRelativePaths);
            if (relativePath is null)
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.InvalidFileName);
            }

            if (!_fileSystem.TryGetFileLength(path, out var byteLength))
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.FileMissing);
            }

            totalBytes += byteLength;
            if (totalBytes > _options.MaxTotalBytes)
            {
                return ClipboardFileReadResult.Skipped(ClipboardFileReadSkipReason.TotalBytesExceeded);
            }

            entries.Add(new ClipboardFileEntry(path, relativePath, byteLength));
        }

        return ClipboardFileReadResult.FromFiles(new ClipboardFileBundleCandidate(entries, observedUtc));
    }

    private static string? CreateUniqueRelativePath(string path, HashSet<string> usedRelativePaths)
    {
        var fileName = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return null;
        }

        var candidate = fileName;
        var extension = Path.GetExtension(fileName);
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var suffix = 2;
        while (!usedRelativePaths.Add(candidate))
        {
            candidate = $"{baseName} ({suffix}){extension}";
            suffix++;
        }

        return candidate;
    }
}

internal interface IClipboardFileDropSource
{
    bool ContainsFileDropList();

    IReadOnlyList<string> GetFileDropList();
}

internal sealed class WinFormsClipboardFileDropSource : IClipboardFileDropSource
{
    public bool ContainsFileDropList() => FormsClipboard.ContainsFileDropList();

    public IReadOnlyList<string> GetFileDropList() => ToArray(FormsClipboard.GetFileDropList());

    private static string[] ToArray(StringCollection collection)
    {
        var values = new string[collection.Count];
        collection.CopyTo(values, 0);
        return values;
    }
}

internal interface IClipboardFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    bool TryGetFileLength(string path, out long byteLength);
}

internal sealed class PhysicalClipboardFileSystem : IClipboardFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool TryGetFileLength(string path, out long byteLength)
    {
        try
        {
            byteLength = new FileInfo(path).Length;
            return true;
        }
        catch (IOException)
        {
            byteLength = 0;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            byteLength = 0;
            return false;
        }
    }
}
