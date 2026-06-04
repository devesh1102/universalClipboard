using System.Windows.Forms;
using UniversalClipboard.Configuration;

namespace UniversalClipboard.Hotkeys;

[Flags]
public enum KeyboardHotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8
}

public sealed record KeyboardHotkey(KeyboardHotkeyModifiers Modifiers, Keys Key)
{
    public static bool TryParse(string? text, out KeyboardHotkey? hotkey)
    {
        hotkey = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var modifiers = KeyboardHotkeyModifiers.None;
        Keys? key = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParseModifier(part, out var modifier))
            {
                modifiers |= modifier;
                continue;
            }

            if (key is not null
                || !Enum.TryParse<Keys>(NormalizeKeyName(part), ignoreCase: true, out var parsedKey)
                || IsModifierKey(parsedKey))
            {
                return false;
            }

            key = parsedKey;
        }

        if (modifiers == KeyboardHotkeyModifiers.None || key is null)
        {
            return false;
        }

        hotkey = new KeyboardHotkey(modifiers, key.Value);
        return true;
    }

    public static string NormalizeOrDefault(string? text)
    {
        return TryParse(text, out var hotkey) && hotkey is not null
            ? hotkey.ToString()
            : AppConfigDefaults.HistoryHotkey;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(KeyboardHotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(KeyboardHotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(KeyboardHotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (Modifiers.HasFlag(KeyboardHotkeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(Key.ToString());
        return string.Join("+", parts);
    }

    private static bool TryParseModifier(string value, out KeyboardHotkeyModifiers modifier)
    {
        modifier = value.Trim().ToLowerInvariant() switch
        {
            "alt" => KeyboardHotkeyModifiers.Alt,
            "ctrl" or "control" => KeyboardHotkeyModifiers.Control,
            "shift" => KeyboardHotkeyModifiers.Shift,
            "win" or "windows" => KeyboardHotkeyModifiers.Windows,
            _ => KeyboardHotkeyModifiers.None
        };

        return modifier != KeyboardHotkeyModifiers.None;
    }

    private static string NormalizeKeyName(string value)
    {
        return value.Trim().ToUpperInvariant() switch
        {
            " " or "SPACE" => nameof(Keys.Space),
            "ESC" => nameof(Keys.Escape),
            "DEL" => nameof(Keys.Delete),
            "INS" => nameof(Keys.Insert),
            _ => value.Trim()
        };
    }

    private static bool IsModifierKey(Keys key) =>
        key is Keys.Control
            or Keys.ControlKey
            or Keys.LControlKey
            or Keys.RControlKey
            or Keys.Alt
            or Keys.Menu
            or Keys.LMenu
            or Keys.RMenu
            or Keys.Shift
            or Keys.ShiftKey
            or Keys.LShiftKey
            or Keys.RShiftKey
            or Keys.LWin
            or Keys.RWin;
}
