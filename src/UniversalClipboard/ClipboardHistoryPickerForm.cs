using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UniversalClipboard.Pasting;

namespace UniversalClipboard;

internal sealed class ClipboardHistoryPickerForm : Form
{
    private static readonly Color WindowBackground = Color.FromArgb(6, 6, 8);
    private static readonly Color PanelBackground = Color.FromArgb(12, 12, 16);
    private static readonly Color CardBackground = Color.FromArgb(18, 18, 23);
    private static readonly Color CardSelectedBackground = Color.FromArgb(37, 99, 235);
    private static readonly Color PrimaryText = Color.FromArgb(244, 244, 245);
    private static readonly Color SecondaryText = Color.FromArgb(161, 161, 170);
    private static readonly Color AccentText = Color.FromArgb(147, 197, 253);

    private readonly ListBox _itemsListBox;
    private readonly TextBox _searchTextBox;
    private readonly Label _statusLabel;
    private readonly Label _hintLabel;
    private readonly List<PickerItem> _allItems = [];
    private string _listStatusText = "Select an item to paste it into the previous window.";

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
        ClientSize = new Size(560, 440);
        KeyPreview = true;
        BackColor = WindowBackground;
        ForeColor = PrimaryText;
        Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        Opacity = 0.94D;
        DoubleBuffered = true;

        var headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 120,
            BackColor = PanelBackground,
            Padding = new Padding(14, 12, 14, 10)
        };

        var titleLabel = new Label
        {
            Dock = DockStyle.Top,
            Height = 28,
            ForeColor = PrimaryText,
            Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold, GraphicsUnit.Point),
            Text = "UniversalClipboard History"
        };

        var searchPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            BackColor = CardBackground,
            Padding = new Padding(10, 8, 10, 4)
        };

        _statusLabel = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = SecondaryText,
            Text = "Loading Redis clipboard history..."
        };

        _searchTextBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            BackColor = CardBackground,
            ForeColor = PrimaryText,
            PlaceholderText = "Search history",
            Enabled = false
        };

        _hintLabel = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = WindowBackground,
            ForeColor = SecondaryText,
            Padding = new Padding(14, 6, 14, 4),
            Text = "Click paste | Enter paste | Esc close"
        };

        _itemsListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            BorderStyle = BorderStyle.None,
            BackColor = WindowBackground,
            ForeColor = PrimaryText,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 64
        };

        _itemsListBox.MouseClick += ItemsListBox_MouseClick;
        _itemsListBox.KeyDown += ItemsListBox_KeyDown;
        _itemsListBox.DrawItem += ItemsListBox_DrawItem;
        _searchTextBox.TextChanged += (_, _) => ApplyFilter();
        _searchTextBox.KeyDown += SearchTextBox_KeyDown;

        searchPanel.Controls.Add(_searchTextBox);
        headerPanel.Controls.Add(_statusLabel);
        headerPanel.Controls.Add(searchPanel);
        headerPanel.Controls.Add(titleLabel);

        Controls.Add(_itemsListBox);
        Controls.Add(_hintLabel);
        Controls.Add(headerPanel);
    }

    public event EventHandler<ClipboardHistoryItemSelectedEventArgs>? ItemSelected;

    public void ShowAtCursor(IWin32Window owner, Point? preferredLocation = null)
    {
        Location = FitToWorkingArea(preferredLocation ?? Cursor.Position, Size);
        Show(owner);
        BringPickerToFront();
    }

    public void ActivatePicker() => BringPickerToFront();

    public void ShowLoading()
    {
        _allItems.Clear();
        _searchTextBox.Enabled = false;
        _searchTextBox.Clear();
        _itemsListBox.Enabled = false;
        _itemsListBox.Items.Clear();
        SetStatus("Loading Redis clipboard history...");
    }

    public void ShowResult(ClipboardHistoryReadResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        _allItems.Clear();
        _itemsListBox.Items.Clear();
        if (!result.HasItems)
        {
            _searchTextBox.Enabled = false;
            _searchTextBox.Clear();
            _itemsListBox.Enabled = false;
            SetStatus(FormatNoItemsMessage(result));
            return;
        }

        foreach (var item in result.Items)
        {
            _allItems.Add(new PickerItem(item));
        }

        _searchTextBox.Enabled = true;
        _itemsListBox.Enabled = true;
        _listStatusText = $"Ready to paste {_allItems.Count} Redis item(s).";
        ApplyFilter();
        _itemsListBox.Focus();
    }

    public void ShowCachedResult(ClipboardHistoryReadResult result)
    {
        ShowResult(result);
        if (result.HasItems)
        {
            _listStatusText = $"Showing {_allItems.Count} cached item(s). Refreshing Redis...";
            SetStatus(_listStatusText);
        }
    }

    public void ShowCachedRefreshFailure()
    {
        if (_allItems.Count > 0)
        {
            _listStatusText = "Showing cached history. Redis refresh failed; check connection.";
            SetStatus(_listStatusText);
        }
    }

    public void ShowClipboardWriteFailure()
    {
        SetStatus("The selected item could not be pasted. It was left on the local clipboard.");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ApplyNativeDarkMode();
        BringPickerToFront();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyNativeDarkMode();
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

    private void ItemsListBox_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        var clickedIndex = _itemsListBox.IndexFromPoint(e.Location);
        if (clickedIndex == ListBox.NoMatches)
        {
            return;
        }

        _itemsListBox.SelectedIndex = clickedIndex;
        SelectCurrentItem();
    }

    private void SearchTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            SelectCurrentItem();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Down && _itemsListBox.Items.Count > 0)
        {
            _itemsListBox.Focus();
            _itemsListBox.SelectedIndex = Math.Max(0, _itemsListBox.SelectedIndex);
            e.Handled = true;
        }
    }

    private void SelectCurrentItem()
    {
        if (_itemsListBox.SelectedIndex < 0 && _itemsListBox.Items.Count > 0)
        {
            _itemsListBox.SelectedIndex = 0;
        }

        if (_itemsListBox.SelectedItem is not PickerItem pickerItem)
        {
            return;
        }

        ItemSelected?.Invoke(
            this,
            new ClipboardHistoryItemSelectedEventArgs(pickerItem.Item));
    }

    private void ApplyFilter()
    {
        if (!_searchTextBox.Enabled && _allItems.Count == 0)
        {
            return;
        }

        var query = _searchTextBox.Text.Trim();
        _itemsListBox.BeginUpdate();
        try
        {
            _itemsListBox.Items.Clear();
            foreach (var item in _allItems)
            {
                if (item.Matches(query))
                {
                    _itemsListBox.Items.Add(item);
                }
            }

            if (_itemsListBox.Items.Count > 0)
            {
                _itemsListBox.SelectedIndex = 0;
                SetStatus(_listStatusText);
            }
            else if (_allItems.Count > 0)
            {
                SetStatus("No matching clipboard items.");
            }
        }
        finally
        {
            _itemsListBox.EndUpdate();
        }
    }

    private void ItemsListBox_DrawItem(object? sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || e.Index >= _itemsListBox.Items.Count)
        {
            return;
        }

        if (_itemsListBox.Items[e.Index] is not PickerItem item)
        {
            return;
        }

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var cardBounds = Rectangle.Inflate(e.Bounds, -8, -5);
        var cardColor = isSelected ? CardSelectedBackground : CardBackground;
        using (var cardPath = CreateRoundedRectangle(cardBounds, 10))
        using (var cardBrush = new SolidBrush(cardColor))
        {
            e.Graphics.FillPath(cardBrush, cardPath);
        }

        var timeBounds = new Rectangle(cardBounds.Left + 12, cardBounds.Top + 8, 76, 20);
        var previewBounds = new Rectangle(cardBounds.Left + 92, cardBounds.Top + 7, cardBounds.Width - 104, 24);
        var detailBounds = new Rectangle(cardBounds.Left + 92, cardBounds.Top + 34, cardBounds.Width - 104, 18);
        var timeColor = isSelected ? Color.White : AccentText;
        var previewColor = Color.White;
        var detailColor = isSelected ? Color.FromArgb(219, 234, 254) : SecondaryText;

        TextRenderer.DrawText(
            e.Graphics,
            item.LocalTime,
            Font,
            timeBounds,
            timeColor,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(
            e.Graphics,
            item.Preview,
            Font,
            previewBounds,
            previewColor,
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(
            e.Graphics,
            $"{item.Item.TextByteLength} bytes | {item.Item.CreatedUtc.ToLocalTime():dd MMM yyyy}",
            Font,
            detailBounds,
            detailColor,
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
    }

    private void SetStatus(string text) => _statusLabel.Text = text;

    private void ApplyNativeDarkMode()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        var enabled = 1;
        _ = DwmSetWindowAttribute(
            Handle,
            DwmWindowAttributeUseImmersiveDarkMode,
            ref enabled,
            Marshal.SizeOf<int>());
        _ = SetWindowTheme(Handle, DarkModeExplorerTheme, null);

        if (_itemsListBox.IsHandleCreated)
        {
            _ = SetWindowTheme(_itemsListBox.Handle, DarkModeExplorerTheme, null);
        }

        if (_searchTextBox.IsHandleCreated)
        {
            _ = SetWindowTheme(_searchTextBox.Handle, DarkModeExplorerTheme, null);
        }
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
        var y = cursor.Y + size.Height > workingArea.Bottom
            && cursor.Y - size.Height >= workingArea.Top
                ? cursor.Y - size.Height
                : Math.Min(cursor.Y, workingArea.Bottom - size.Height);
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

    private static GraphicsPath CreateRoundedRectangle(Rectangle bounds, int radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int DwmWindowAttributeUseImmersiveDarkMode = 20;
    private const string DarkModeExplorerTheme = "DarkMode_Explorer";

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(
        IntPtr hwnd,
        string? pszSubAppName,
        string? pszSubIdList);

    private sealed class PickerItem
    {
        public PickerItem(ClipboardHistoryItem item)
        {
            Item = item;
            Preview = item.Text
                .ReplaceLineEndings(" ")
                .Replace('\t', ' ')
                .Trim();
            if (Preview.Length > 140)
            {
                Preview = string.Concat(Preview.AsSpan(0, 139), "...");
            }

            LocalTime = item.CreatedUtc.ToLocalTime().ToString("HH:mm:ss");
        }

        public ClipboardHistoryItem Item { get; }

        public string Preview { get; }

        public string LocalTime { get; }

        public bool Matches(string query)
            => string.IsNullOrWhiteSpace(query)
                || Preview.Contains(query, StringComparison.OrdinalIgnoreCase)
                || Item.Text.Contains(query, StringComparison.OrdinalIgnoreCase);

        public override string ToString() => $"{LocalTime}  {Preview}  ({Item.TextByteLength} bytes)";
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
