using System.Windows.Forms;
using UniversalClipboard.Configuration;
using UniversalClipboard.Hotkeys;
using Xunit;

namespace UniversalClipboard.Tests.Hotkeys;

public sealed class KeyboardHotkeyTests
{
    [Theory]
    [InlineData("Alt+V", KeyboardHotkeyModifiers.Alt, Keys.V, "Alt+V")]
    [InlineData("Control+Shift+Space", KeyboardHotkeyModifiers.Control | KeyboardHotkeyModifiers.Shift, Keys.Space, "Ctrl+Shift+Space")]
    [InlineData("Ctrl+Alt+Delete", KeyboardHotkeyModifiers.Control | KeyboardHotkeyModifiers.Alt, Keys.Delete, "Ctrl+Alt+Delete")]
    public void TryParseAcceptsModifierKeyCombinations(
        string text,
        KeyboardHotkeyModifiers expectedModifiers,
        Keys expectedKey,
        string expectedText)
    {
        var result = KeyboardHotkey.TryParse(text, out var hotkey);

        Assert.True(result);
        Assert.NotNull(hotkey);
        Assert.Equal(expectedModifiers, hotkey.Modifiers);
        Assert.Equal(expectedKey, hotkey.Key);
        Assert.Equal(expectedText, hotkey.ToString());
    }

    [Theory]
    [InlineData("V")]
    [InlineData("Alt")]
    [InlineData("Alt+Ctrl")]
    [InlineData("Alt+V+X")]
    public void TryParseRejectsUnsafeOrAmbiguousCombinations(string text)
    {
        Assert.False(KeyboardHotkey.TryParse(text, out _));
    }

    [Fact]
    public void NormalizeOrDefaultFallsBackToDefaultForInvalidValue()
    {
        Assert.Equal(AppConfigDefaults.HistoryHotkey, KeyboardHotkey.NormalizeOrDefault("V"));
    }
}
