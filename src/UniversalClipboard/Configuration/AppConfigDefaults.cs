namespace UniversalClipboard.Configuration;

public static class AppConfigDefaults
{
    public const int MaxTextBytes = 64 * 1024;
    public const int HistoryLimit = 100;
    public const int HistoryPickerLimit = 20;
    public const string HistoryHotkey = "Alt+V";
    public const bool UploadEnabled = false;
    public const bool SystemClipboardSyncEnabled = false;
}
