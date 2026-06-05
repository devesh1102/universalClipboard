using System;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using UniversalClipboard.Configuration;
using UniversalClipboard.Diagnostics;

namespace UniversalClipboard;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        try
        {
            ConfigureExceptionLogging();
            ApplicationLog.WriteInformation("Application starting." + Environment.NewLine + CreateStartupSnapshot());

            var originalCurrentDirectory = Environment.CurrentDirectory;
            Environment.CurrentDirectory = AppContext.BaseDirectory;
            ApplicationLog.WriteInformation(
                $"Current directory set from '{originalCurrentDirectory}' to '{Environment.CurrentDirectory}'.");

            ApplyCommandLinePreferences(args);

            using var singleInstance = SingleInstanceGuard.Acquire();
            if (!singleInstance.HasHandle)
            {
                ApplicationLog.WriteInformation("Another UniversalClipboard instance is already running; exiting.");
                return;
            }

            ApplicationConfiguration.Initialize();
            using var context = new TrayApplicationContext();
            ApplicationLog.WriteInformation("Tray application context initialized; entering message loop.");
            Application.Run(context);
            ApplicationLog.WriteInformation("Application message loop exited.");
        }
        catch (Exception exception)
        {
            ApplicationLog.WriteException("Fatal startup exception.", exception);
            ShowFatalStartupError(exception);
        }
    }

    private static void ConfigureExceptionLogging()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, args) =>
            ApplicationLog.WriteException("Unhandled WinForms UI thread exception.", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                ApplicationLog.WriteException("Unhandled application domain exception.", exception);
            }
            else
            {
                ApplicationLog.WriteWarning(
                    $"Unhandled application domain exception object type: {args.ExceptionObject?.GetType().FullName ?? "<unknown>"}");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
            ApplicationLog.WriteException("Unobserved task exception.", args.Exception);
    }

    private static void ApplyCommandLinePreferences(IReadOnlyList<string> args)
    {
        bool? systemClipboardSyncEnabled = null;
        foreach (var arg in args)
        {
            if (SystemClipboardSyncPreference.TryParseArgument(arg, out var enabled))
            {
                systemClipboardSyncEnabled = enabled;
            }
        }

        if (systemClipboardSyncEnabled is null)
        {
            return;
        }

        SystemClipboardSyncPreference
            .SetEnabledAsync(new JsonAppConfigStore(), systemClipboardSyncEnabled.Value)
            .GetAwaiter()
            .GetResult();
        ApplicationLog.WriteInformation("System clipboard sync preference applied from command line.");
    }

    private static string CreateStartupSnapshot()
    {
        var snapshot = new StringBuilder()
            .Append("ProcessPath=")
            .AppendLine(Environment.ProcessPath ?? "<unknown>")
            .Append("ApplicationExecutablePath=")
            .AppendLine(Application.ExecutablePath)
            .Append("BaseDirectory=")
            .AppendLine(AppContext.BaseDirectory)
            .Append("CurrentDirectory=")
            .AppendLine(Environment.CurrentDirectory)
            .Append("OSVersion=")
            .AppendLine(Environment.OSVersion.ToString())
            .Append("UserInteractive=")
            .AppendLine(Environment.UserInteractive.ToString());

        return snapshot.ToString();
    }

    private static void ShowFatalStartupError(Exception exception)
    {
        var logPath = ApplicationLog.TryGetDefaultStartupLogPath();
        var logLocationText = string.IsNullOrWhiteSpace(logPath)
            ? "The startup log path is unavailable."
            : $"Details were written to:{Environment.NewLine}{logPath}";

        MessageBox.Show(
            $"UniversalClipboard could not start.{Environment.NewLine}{Environment.NewLine}Error type: {exception.GetType().FullName}{Environment.NewLine}{Environment.NewLine}{logLocationText}",
            ApplicationMetadata.DisplayName,
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
