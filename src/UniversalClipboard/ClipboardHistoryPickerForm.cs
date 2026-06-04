using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UniversalClipboard.Pasting;

namespace UniversalClipboard;

internal sealed class ClipboardHistoryPickerForm : Form
{
    private readonly ListBox _itemsListBox;
    private readonly Label _statusLabel;

    public ClipboardHistoryPickerForm()
    {
        Text = "UniversalClipboard History";
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        ClientSize = new Size(460, 360);
        KeyPreview = true;

        _statusLabel = new Label
        {
            Dock = DockStyle.Top,
            Height = 38,
            Padding = new Padding(10, 8, 10, 4),
            Text = "Loading Redis clipboard history..."
        };
        _itemsListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false
        };

        _itemsListBox.DoubleClick += (_, _) => SelectCurrentItem();
        _itemsListBox.KeyDown += ItemsListBox_KeyDown;
        Controls.Add(_itemsListBox);
        Controls.Add(_statusLabel);
    }

    public event EventHandler<ClipboardHistoryItemSelectedEventArgs>? ItemSelected;

    public void ShowAtCursor(IWin32Window owner)
    {
        var cursor = Cursor.Position;
        Location = FitToWorkingArea(cursor, Size);
        Show(owner);
        BringPickerToFront();
    }

    public void ShowLoading()
    {
        _itemsListBox.Enabled = false;
        _itemsListBox.Items.Clear();
        _statusLabel.Text = "Loading Redis clipboard history...";
    }

    public void ShowResult(ClipboardHistoryReadResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        _itemsListBox.Items.Clear();
        if (!result.HasItems)
        {
            _itemsListBox.Enabled = false;
            _statusLabel.Text = FormatNoItemsMessage(result);
            return;
        }

        foreach (var item in result.Items)
        {
            _itemsListBox.Items.Add(new PickerItem(item));
        }

        _itemsListBox.Enabled = true;
        _itemsListBox.SelectedIndex = 0;
        _statusLabel.Text = "Select an item to copy it to the local clipboard.";
        _itemsListBox.Focus();
    }

    public void ShowClipboardWriteFailure()
    {
        _statusLabel.Text = "The selected item could not be copied to the local clipboard.";
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        BringPickerToFront();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Close();
        }
    }

    private void ItemsListBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            SelectCurrentItem();
            e.Handled = true;
        }
    }

    private void SelectCurrentItem()
    {
        if (_itemsListBox.SelectedItem is not PickerItem pickerItem)
        {
            return;
        }

        ItemSelected?.Invoke(
            this,
            new ClipboardHistoryItemSelectedEventArgs(pickerItem.Item));
    }

    private void BringPickerToFront()
    {
        TopMost = true;
        BringToFront();
        Activate();
        SetForegroundWindow(Handle);
    }

    private static Point FitToWorkingArea(Point cursor, Size size)
    {
        var workingArea = Screen.FromPoint(cursor).WorkingArea;
        var x = Math.Min(cursor.X, workingArea.Right - size.Width);
        var y = Math.Min(cursor.Y, workingArea.Bottom - size.Height);
        x = Math.Max(workingArea.Left, x);
        y = Math.Max(workingArea.Top, y);
        return new Point(x, y);
    }

    private static string FormatNoItemsMessage(ClipboardHistoryReadResult result)
    {
        if (result.SkipReason is not null)
        {
            return result.SkipReason.Value switch
            {
                ClipboardPasteSkipReason.NotConfigured => "Configure Redis before opening clipboard history.",
                ClipboardPasteSkipReason.MissingSecret => "Redis access key is missing. Re-enter it in Configure Redis.",
                ClipboardPasteSkipReason.NoClip => "No Redis clipboard items are available.",
                ClipboardPasteSkipReason.InvalidClip => "No valid text clipboard items were found.",
                _ => "Clipboard history is not available."
            };
        }

        return result.FailureReason switch
        {
            ClipboardPasteFailureReason.RedisUnavailable => "Redis is unavailable. Check the endpoint, network, and access key.",
            ClipboardPasteFailureReason.Cancelled => "Clipboard history load was cancelled.",
            ClipboardPasteFailureReason.Unknown => "Clipboard history could not be loaded.",
            _ => "Clipboard history is not available."
        };
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private sealed class PickerItem
    {
        public PickerItem(ClipboardHistoryItem item)
        {
            Item = item;
        }

        public ClipboardHistoryItem Item { get; }

        public override string ToString()
        {
            var preview = Item.Text
                .ReplaceLineEndings(" ")
                .Replace('\t', ' ')
                .Trim();
            if (preview.Length > 90)
            {
                preview = string.Concat(preview.AsSpan(0, 89), "...");
            }

            var localTime = Item.CreatedUtc.ToLocalTime().ToString("HH:mm:ss");
            return $"{localTime}  {preview}  ({Item.TextByteLength} bytes)";
        }
    }
}

internal sealed class ClipboardHistoryItemSelectedEventArgs : EventArgs
{
    public ClipboardHistoryItemSelectedEventArgs(ClipboardHistoryItem item)
    {
        Item = item;
    }

    public ClipboardHistoryItem Item { get; }
}
