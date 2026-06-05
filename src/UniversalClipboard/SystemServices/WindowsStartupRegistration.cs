using Microsoft.Win32;

namespace UniversalClipboard.SystemServices;

internal interface IStartupRegistration
{
    bool IsEnabled();

    void Enable();

    void Disable();
}

internal sealed class UnavailableStartupRegistration : IStartupRegistration
{
    private readonly string _reason;

    public UnavailableStartupRegistration(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        _reason = reason;
    }

    public bool IsEnabled() => throw new IOException(_reason);

    public void Enable() => throw new IOException(_reason);

    public void Disable() => throw new IOException(_reason);
}

internal sealed class WindowsStartupRegistration : IStartupRegistration
{
    internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly string _applicationName;
    private readonly string _executablePath;

    public WindowsStartupRegistration(string applicationName, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(applicationName))
        {
            throw new ArgumentException("Application name is required.", nameof(applicationName));
        }

        _applicationName = applicationName.Trim();
        _executablePath = NormalizeExecutablePath(executablePath);
    }

    public bool IsEnabled()
    {
        using var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        var value = runKey?.GetValue(_applicationName) as string;
        return string.Equals(value?.Trim(), BuildRunCommand(_executablePath), StringComparison.OrdinalIgnoreCase);
    }

    public void Enable()
    {
        using var runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new IOException("Windows startup registry key could not be opened.");
        runKey.SetValue(_applicationName, BuildRunCommand(_executablePath), RegistryValueKind.String);
    }

    public void Disable()
    {
        using var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        runKey?.DeleteValue(_applicationName, throwOnMissingValue: false);
    }

    internal static string BuildRunCommand(string executablePath)
        => $"\"{NormalizeExecutablePath(executablePath)}\"";

    private static string NormalizeExecutablePath(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path is required.", nameof(executablePath));
        }

        var normalizedPath = executablePath.Trim().Trim('"');
        if (normalizedPath.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException("Executable path cannot contain quotes.", nameof(executablePath));
        }

        return normalizedPath;
    }
}
