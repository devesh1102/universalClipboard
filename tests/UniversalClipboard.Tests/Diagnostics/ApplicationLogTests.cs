using UniversalClipboard.Diagnostics;
using Xunit;

namespace UniversalClipboard.Tests.Diagnostics;

public sealed class ApplicationLogTests
{
    [Fact]
    public void DefaultStartupLogPathUsesCurrentUserLocalAppData()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.StartsWith(localAppData, ApplicationLog.DefaultStartupLogPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(
            Path.Combine(ApplicationMetadata.DisplayName, ApplicationLog.LogDirectoryName, ApplicationLog.StartupLogFileName),
            ApplicationLog.DefaultStartupLogPath,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WriteInformationCreatesLogDirectoryAndFile()
    {
        var directory = CreateTemporaryDirectoryPath();
        var logPath = Path.Combine(directory, ApplicationLog.LogDirectoryName, ApplicationLog.StartupLogFileName);

        try
        {
            ApplicationLog.WriteInformation("Startup diagnostics test message.", logPath);

            var content = File.ReadAllText(logPath);
            Assert.Contains("[Information]", content);
            Assert.Contains("Startup diagnostics test message.", content);
        }
        finally
        {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void WriteExceptionIncludesPrivacySafeExceptionDetails()
    {
        var directory = CreateTemporaryDirectoryPath();
        var logPath = Path.Combine(directory, ApplicationLog.LogDirectoryName, ApplicationLog.StartupLogFileName);
        const string copiedText = "copied clipboard text must not appear";
        var exception = CreateThrownException(copiedText);

        try
        {
            ApplicationLog.WriteException("Startup diagnostics exception.", exception, logPath);

            var content = File.ReadAllText(logPath);
            Assert.Contains("[Error]", content);
            Assert.Contains("Startup diagnostics exception.", content);
            Assert.Contains(nameof(InvalidOperationException), content);
            Assert.Contains(nameof(ArgumentException), content);
            Assert.DoesNotContain(copiedText, content);
            Assert.DoesNotContain("inner copied text must not appear", content);
        }
        finally
        {
            DeleteTemporaryDirectory(directory);
        }
    }

    private static string CreateTemporaryDirectoryPath()
        => Path.Combine(
            Path.GetTempPath(),
            "UniversalClipboard.Tests",
            Guid.NewGuid().ToString("N"));

    private static Exception CreateThrownException(string message)
    {
        try
        {
            throw new InvalidOperationException(
                message,
                new ArgumentException("inner copied text must not appear"));
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static void DeleteTemporaryDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
