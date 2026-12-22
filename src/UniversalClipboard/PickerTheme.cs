using System.Security;
using Microsoft.Win32;

namespace UniversalClipboard;

internal sealed record PickerTheme(
    Color WindowBackground,
    Color PanelBackground,
    Color CardBackground,
    Color CardSelectedBackground,
    Color PrimaryText,
    Color SecondaryText,
    Color SelectedText,
    Color SelectedSecondaryText,
    Color AccentText,
    bool DarkTitleBar)
{
    public static PickerTheme Current()
    {
        var light = true;
        try
        {
            light = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is not int value || value != 0;
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
        {
        }

        return Create(light, SystemInformation.HighContrast);
    }

    internal static PickerTheme Create(bool light, bool highContrast)
    {
        if (highContrast)
        {
            return new PickerTheme(
                SystemColors.Window, SystemColors.Window, SystemColors.Window, SystemColors.Highlight,
                SystemColors.WindowText, SystemColors.WindowText, SystemColors.HighlightText,
                SystemColors.HighlightText, SystemColors.WindowText, false);
        }

        return light
            ? new PickerTheme(
                Color.FromArgb(248, 249, 252), Color.FromArgb(233, 236, 242),
                Color.White, Color.FromArgb(218, 231, 250),
                Color.FromArgb(26, 31, 40), Color.FromArgb(78, 88, 104),
                Color.FromArgb(26, 31, 40), Color.FromArgb(78, 88, 104),
                Color.FromArgb(28, 91, 174), false)
            : new PickerTheme(
                Color.FromArgb(19, 21, 28), Color.FromArgb(27, 30, 39),
                Color.FromArgb(30, 33, 43), Color.FromArgb(38, 51, 72),
                Color.FromArgb(241, 243, 248), Color.FromArgb(164, 173, 190),
                Color.FromArgb(241, 243, 248), Color.FromArgb(164, 173, 190),
                Color.FromArgb(119, 175, 255), true);
    }
}
