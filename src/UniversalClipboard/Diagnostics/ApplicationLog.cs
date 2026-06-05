using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Text;

namespace UniversalClipboard.Diagnostics;

internal static class ApplicationLog
{
    public const string LogDirectoryName = "logs";
    public const string StartupLogFileName = "startup.log";

    public static string DefaultLogDirectory => Path.Combine(
        GetLocalApplicationDataDirectory(),
        ApplicationMetadata.DisplayName,
        LogDirectoryName);

    public static string DefaultStartupLogPath => Path.Combine(
        DefaultLogDirectory,
        StartupLogFileName);

    public static string? TryGetDefaultStartupLogPath()
    {
        try
        {
            return DefaultStartupLogPath;
        }
        catch (Exception exception) when (IsExpectedLogFailure(exception))
        {
            Trace.WriteLine($"UniversalClipboard log path unavailable: {exception.GetType().FullName}");
            return null;
        }
    }

    public static void WriteInformation(string message, string? logPath = null)
        => Write("Information", message, exception: null, logPath);

    public static void WriteWarning(string message, string? logPath = null)
        => Write("Warning", message, exception: null, logPath);

    public static void WriteException(string message, Exception exception, string? logPath = null)
        => Write("Error", message, exception, logPath);

    private static void Write(
        string severity,
        string message,
        Exception? exception,
        string? logPath)
    {
        try
        {
            var targetLogPath = string.IsNullOrWhiteSpace(logPath)
                ? DefaultStartupLogPath
                : logPath;
            var directory = Path.GetDirectoryName(targetLogPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("The log file path must include a directory.");
            }

            Directory.CreateDirectory(directory);
            File.AppendAllText(targetLogPath, FormatEntry(severity, message, exception), Encoding.UTF8);
        }
        catch (Exception logException) when (IsExpectedLogFailure(logException))
        {
            Trace.WriteLine($"UniversalClipboard logging failed: {logException.GetType().FullName}");
        }
    }

    private static string FormatEntry(string severity, string message, Exception? exception)
    {
        var entry = new StringBuilder()
            .Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
            .Append(" [")
            .Append(severity)
            .Append("] ")
            .AppendLine(message);

        if (exception is not null)
        {
            AppendExceptionMetadata(entry, exception);
        }

        return entry
            .AppendLine()
            .ToString();
    }

    private static void AppendExceptionMetadata(StringBuilder entry, Exception exception, int depth = 0)
    {
        var indent = new string(' ', depth * 2);
        entry
            .Append(indent)
            .Append("ExceptionType=")
            .AppendLine(exception.GetType().FullName)
            .Append(indent)
            .Append("HResult=0x")
            .AppendLine(exception.HResult.ToString("X8", CultureInfo.InvariantCulture));

        if (exception.TargetSite is { } targetSite)
        {
            entry
                .Append(indent)
                .Append("TargetSite=")
                .Append(targetSite.DeclaringType?.FullName)
                .Append('.')
                .AppendLine(targetSite.Name);
        }

        if (!string.IsNullOrWhiteSpace(exception.StackTrace))
        {
            entry
                .Append(indent)
                .AppendLine("StackTrace:")
                .AppendLine(exception.StackTrace);
        }

        if (exception.InnerException is not null)
        {
            entry
                .Append(indent)
                .AppendLine("InnerException:");
            AppendExceptionMetadata(entry, exception.InnerException, depth + 1);
        }
    }

    private static string GetLocalApplicationDataDirectory()
    {
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new InvalidOperationException("The current user local application data directory is unavailable.");
        }

        return localApplicationData;
    }

    private static bool IsExpectedLogFailure(Exception exception)
        => exception is IOException
            or UnauthorizedAccessException
            or SecurityException
            or InvalidOperationException
            or ArgumentException
            or NotSupportedException;
}
