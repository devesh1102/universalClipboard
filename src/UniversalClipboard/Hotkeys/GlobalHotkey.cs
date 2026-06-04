using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UniversalClipboard.Hotkeys;

internal sealed class GlobalHotkey : IDisposable
{
    private const int HotkeyId = 0x5543;
    private const uint ModNoRepeat = 0x4000;
    private readonly ClipboardShellForm _shellForm;
    private bool _registered;
    private bool _disposed;

    public GlobalHotkey(ClipboardShellForm shellForm)
    {
        _shellForm = shellForm ?? throw new ArgumentNullException(nameof(shellForm));
        _shellForm.HotkeyPressed += ShellForm_HotkeyPressed;
    }

    public event EventHandler? Pressed;

    public string RegisteredHotkeyText { get; private set; } = string.Empty;

    public bool Register(string? hotkeyText)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Unregister();

        if (!KeyboardHotkey.TryParse(
                KeyboardHotkey.NormalizeOrDefault(hotkeyText),
                out var hotkey)
            || hotkey is null)
        {
            return false;
        }

        var modifiers = ToNativeModifiers(hotkey.Modifiers) | ModNoRepeat;
        _registered = RegisterHotKey(_shellForm.Handle, HotkeyId, modifiers, (uint)hotkey.Key);
        RegisteredHotkeyText = _registered ? hotkey.ToString() : string.Empty;
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered)
        {
            return;
        }

        UnregisterHotKey(_shellForm.Handle, HotkeyId);
        _registered = false;
        RegisteredHotkeyText = string.Empty;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Unregister();
        _shellForm.HotkeyPressed -= ShellForm_HotkeyPressed;
        _disposed = true;
    }

    private void ShellForm_HotkeyPressed(object? sender, HotkeyPressedEventArgs e)
    {
        if (e.Id == HotkeyId)
        {
            Pressed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static uint ToNativeModifiers(KeyboardHotkeyModifiers modifiers)
    {
        uint nativeModifiers = 0;
        if (modifiers.HasFlag(KeyboardHotkeyModifiers.Alt))
        {
            nativeModifiers |= 0x0001;
        }

        if (modifiers.HasFlag(KeyboardHotkeyModifiers.Control))
        {
            nativeModifiers |= 0x0002;
        }

        if (modifiers.HasFlag(KeyboardHotkeyModifiers.Shift))
        {
            nativeModifiers |= 0x0004;
        }

        if (modifiers.HasFlag(KeyboardHotkeyModifiers.Windows))
        {
            nativeModifiers |= 0x0008;
        }

        return nativeModifiers;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

internal sealed class HotkeyPressedEventArgs : EventArgs
{
    public HotkeyPressedEventArgs(int id)
    {
        Id = id;
    }

    public int Id { get; }
}
