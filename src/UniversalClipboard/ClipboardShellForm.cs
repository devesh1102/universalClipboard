using System.Drawing;
using System.Windows.Forms;
using UniversalClipboard.Clipboard;
using UniversalClipboard.Hotkeys;

namespace UniversalClipboard;

internal sealed class ClipboardShellForm : Form
{
    public ClipboardShellForm()
    {
        Text = ApplicationMetadata.DisplayName;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        WindowState = FormWindowState.Minimized;
        Size = new Size(0, 0);
    }

    internal event EventHandler? ClipboardUpdated;

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);

        if (m.Msg == ClipboardNativeMethods.WmClipboardUpdate)
        {
            ClipboardUpdated?.Invoke(this, EventArgs.Empty);
        }
        else if (m.Msg == 0x0312)
        {
            HotkeyPressed?.Invoke(this, new HotkeyPressedEventArgs(m.WParam.ToInt32()));
        }
    }

    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(false);
    }

    internal event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;
}
