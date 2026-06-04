using System.Drawing;
using System.Windows.Forms;
using UniversalClipboard.Clipboard;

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
    }

    protected override void SetVisibleCore(bool value)
    {
        base.SetVisibleCore(false);
    }
}
