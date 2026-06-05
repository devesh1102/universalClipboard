namespace UniversalClipboard.Configuration;

public static class SystemClipboardSyncPreference
{
    public const string EnableArgument = "--enable-system-clipboard-sync";
    public const string DisableArgument = "--disable-system-clipboard-sync";

    public static bool TryParseArgument(string? argument, out bool enabled)
    {
        enabled = false;
        if (string.Equals(argument, EnableArgument, StringComparison.OrdinalIgnoreCase))
        {
            enabled = true;
            return true;
        }

        if (string.Equals(argument, DisableArgument, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static async ValueTask SetEnabledAsync(
        IAppConfigStore configStore,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configStore);

        var config = await configStore
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? new AppConfig();

        await configStore
            .SaveAsync(config with { SystemClipboardSyncEnabled = enabled }, cancellationToken)
            .ConfigureAwait(false);
    }
}
