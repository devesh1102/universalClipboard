using System.Runtime.InteropServices;
using UniversalClipboard.Clipboard;
using Xunit;

namespace UniversalClipboard.Tests.Clipboard;

public sealed class WinFormsClipboardFileReaderTests
{
    [Fact]
    public void TryReadFilesReturnsFileBundleCandidateWhenFileDropListExists()
    {
        var observedUtc = DateTimeOffset.UnixEpoch;
        var source = new FakeClipboardFileDropSource(
            containsFiles: true,
            ["C:\\docs\\first.txt", "D:\\other\\second.txt"]);
        var fileSystem = new FakeClipboardFileSystem
        {
            Files =
            {
                ["C:\\docs\\first.txt"] = 10,
                ["D:\\other\\second.txt"] = 20
            }
        };
        var reader = CreateReader(source, fileSystem);

        var result = reader.TryReadFiles(observedUtc);

        Assert.True(result.HasFiles);
        Assert.Equal(observedUtc, result.Candidate?.ObservedUtc);
        Assert.Equal(2, result.Candidate?.FileCount);
        Assert.Equal(30, result.Candidate?.TotalByteLength);
        Assert.Equal(["first.txt", "second.txt"], result.Candidate?.Files.Select(static file => file.RelativePath));
    }

    [Fact]
    public void TryReadFilesSkipsWhenClipboardHasNoFileDropList()
    {
        var source = new FakeClipboardFileDropSource(containsFiles: false, []);
        var reader = CreateReader(source);

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.NoFileDropFormat, result.SkipReason);
        Assert.Equal(1, source.ContainsFileDropCalls);
        Assert.Equal(0, source.GetFileDropCalls);
    }

    [Fact]
    public void TryReadFilesSkipsEmptyFileDropList()
    {
        var reader = CreateReader(new FakeClipboardFileDropSource(containsFiles: true, []));

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.EmptyFileDropList, result.SkipReason);
    }

    [Fact]
    public void TryReadFilesSkipsWhenFileCountLimitIsExceeded()
    {
        var reader = CreateReader(
            new FakeClipboardFileDropSource(containsFiles: true, ["C:\\a.txt", "C:\\b.txt"]),
            options: new ClipboardFileReadOptions(maxFileCount: 1, maxTotalBytes: 100));

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.TooManyFiles, result.SkipReason);
    }

    [Fact]
    public void TryReadFilesSkipsDirectoriesForFirstFileSupportVersion()
    {
        var source = new FakeClipboardFileDropSource(containsFiles: true, ["C:\\folder"]);
        var fileSystem = new FakeClipboardFileSystem
        {
            Directories = { "C:\\folder" }
        };
        var reader = CreateReader(source, fileSystem);

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.DirectoryNotSupported, result.SkipReason);
    }

    [Fact]
    public void TryReadFilesSkipsMissingFiles()
    {
        var reader = CreateReader(new FakeClipboardFileDropSource(containsFiles: true, ["C:\\missing.txt"]));

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.FileMissing, result.SkipReason);
    }

    [Fact]
    public void TryReadFilesSkipsWhenFileLengthCannotBeReadAfterExistenceCheck()
    {
        var source = new FakeClipboardFileDropSource(containsFiles: true, ["C:\\disappeared.txt"]);
        var fileSystem = new FakeClipboardFileSystem
        {
            Files = { ["C:\\disappeared.txt"] = 1 },
            FilesWithUnreadableLength = { "C:\\disappeared.txt" }
        };
        var reader = CreateReader(source, fileSystem);

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.FileMissing, result.SkipReason);
    }

    [Fact]
    public void TryReadFilesSkipsWhenTotalByteLimitIsExceeded()
    {
        var source = new FakeClipboardFileDropSource(
            containsFiles: true,
            ["C:\\a.txt", "C:\\b.txt"]);
        var fileSystem = new FakeClipboardFileSystem
        {
            Files =
            {
                ["C:\\a.txt"] = 60,
                ["C:\\b.txt"] = 50
            }
        };
        var reader = CreateReader(
            source,
            fileSystem,
            new ClipboardFileReadOptions(maxFileCount: 10, maxTotalBytes: 100));

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.TotalBytesExceeded, result.SkipReason);
    }

    [Fact]
    public void TryReadFilesCreatesUniqueRelativeNamesForDuplicateFileNames()
    {
        var source = new FakeClipboardFileDropSource(
            containsFiles: true,
            ["C:\\one\\same.txt", "C:\\two\\same.txt"]);
        var fileSystem = new FakeClipboardFileSystem
        {
            Files =
            {
                ["C:\\one\\same.txt"] = 1,
                ["C:\\two\\same.txt"] = 2
            }
        };
        var reader = CreateReader(source, fileSystem);

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.Equal(["same.txt", "same (2).txt"], result.Candidate?.Files.Select(static file => file.RelativePath));
    }

    [Fact]
    public void TryReadFilesRetriesTransientClipboardLockFailure()
    {
        var source = new FakeClipboardFileDropSource(
            containsFiles: true,
            ["C:\\file.txt"],
            failuresBeforeSuccess: 1);
        var fileSystem = new FakeClipboardFileSystem
        {
            Files = { ["C:\\file.txt"] = 1 }
        };
        var delay = new CountingClipboardRetryDelay();
        var reader = CreateReader(source, fileSystem, retryDelay: delay);

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.True(result.HasFiles);
        Assert.Equal(1, delay.WaitCalls);
        Assert.Equal(2, source.ContainsFileDropCalls);
    }

    [Fact]
    public void TryReadFilesSkipsUnavailableAfterRetryAttemptsAreExhausted()
    {
        var source = new FakeClipboardFileDropSource(
            containsFiles: true,
            ["C:\\file.txt"],
            failuresBeforeSuccess: 10);
        var delay = new CountingClipboardRetryDelay();
        var reader = CreateReader(source, retryDelay: delay);

        var result = reader.TryReadFiles(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasFiles);
        Assert.Equal(ClipboardFileReadSkipReason.ClipboardUnavailable, result.SkipReason);
        Assert.Equal(WinFormsClipboardFileReader.DefaultMaxAttempts - 1, delay.WaitCalls);
        Assert.Equal(WinFormsClipboardFileReader.DefaultMaxAttempts, source.ContainsFileDropCalls);
        Assert.Equal(0, source.GetFileDropCalls);
    }

    private static WinFormsClipboardFileReader CreateReader(
        FakeClipboardFileDropSource source,
        FakeClipboardFileSystem? fileSystem = null,
        ClipboardFileReadOptions? options = null,
        IClipboardRetryDelay? retryDelay = null)
        => new(
            source,
            fileSystem ?? new FakeClipboardFileSystem(),
            options ?? new ClipboardFileReadOptions(),
            WinFormsClipboardFileReader.DefaultMaxAttempts,
            TimeSpan.Zero,
            retryDelay ?? new CountingClipboardRetryDelay());

    private sealed class FakeClipboardFileDropSource(
        bool containsFiles,
        IReadOnlyList<string> filePaths,
        int failuresBeforeSuccess = 0) : IClipboardFileDropSource
    {
        private int _remainingFailures = failuresBeforeSuccess;

        public int ContainsFileDropCalls { get; private set; }

        public int GetFileDropCalls { get; private set; }

        public bool ContainsFileDropList()
        {
            ContainsFileDropCalls++;
            ThrowIfTransientFailureRemains();
            return containsFiles;
        }

        public IReadOnlyList<string> GetFileDropList()
        {
            GetFileDropCalls++;
            ThrowIfTransientFailureRemains();
            return filePaths;
        }

        private void ThrowIfTransientFailureRemains()
        {
            if (_remainingFailures <= 0)
            {
                return;
            }

            _remainingFailures--;
            throw new ExternalException("Clipboard is temporarily unavailable.");
        }
    }

    private sealed class FakeClipboardFileSystem : IClipboardFileSystem
    {
        public Dictionary<string, long> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> FilesWithUnreadableLength { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool FileExists(string path) => Files.ContainsKey(path);

        public bool DirectoryExists(string path) => Directories.Contains(path);

        public bool TryGetFileLength(string path, out long byteLength)
        {
            if (FilesWithUnreadableLength.Contains(path) || !Files.TryGetValue(path, out byteLength))
            {
                byteLength = 0;
                return false;
            }

            return true;
        }
    }

    private sealed class CountingClipboardRetryDelay : IClipboardRetryDelay
    {
        public int WaitCalls { get; private set; }

        public void Wait(TimeSpan delay)
        {
            WaitCalls++;
        }
    }
}
