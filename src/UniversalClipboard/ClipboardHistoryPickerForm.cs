using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UniversalClipboard.Images;
using UniversalClipboard.Pasting;

namespace UniversalClipboard;

internal sealed class ClipboardHistoryPickerForm : DpiAwareForm
{
    private readonly PickerTheme _theme;
    private Color WindowBackground => _theme.WindowBackground;
    private Color PanelBackground => _theme.PanelBackground;
    private Color CardBackground => _theme.CardBackground;
    private Color CardSelectedBackground => _theme.CardSelectedBackground;
    private Color PrimaryText => _theme.PrimaryText;
    private Color SecondaryText => _theme.SecondaryText;
    private Color AccentText => _theme.AccentText;

    private readonly ListBox _itemsListBox;
    private readonly TextBox _searchTextBox;
    private readonly Label _statusLabel;
    private readonly Label _hintLabel;
    private readonly FlowLayoutPanel _imageSetupPanel;
    private readonly Dictionary<string, Button> _filterButtons = new(StringComparer.Ordinal);
    private Font _detailFont;
    private Font _badgeFont;
    private readonly List<PickerItem> _allItems = [];
    private readonly ImageClipService? _imageService;
    private readonly Dictionary<string, Image> _thumbnails = new(StringComparer.Ordinal);
    private readonly HashSet<string> _thumbnailPending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _thumbnailFailed = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _thumbnailGate = new(2, 2);
    private readonly CancellationTokenSource _thumbnailCancellation = new();
    private string _kindFilter = "All";
    private bool? _imageSyncEnabled;
    private bool _imageSyncUnavailable;
    private bool _hasShownHistory;
    private string _listStatusText = "Select an item to paste it into the previous window.";

    public ClipboardHistoryPickerForm(ImageClipService? imageService = null, PickerTheme? theme = null)
        : base(new Size(590, 550))
    {
        _imageService = imageService;
        _theme = theme ?? PickerTheme.Current();
        Text = "UniversalClipboard History";
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        KeyPreview = true;
        BackColor = WindowBackground;
        ForeColor = PrimaryText;
        Font = new Font("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
        _detailFont = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        _badgeFont = new Font("Segoe UI Semibold", 9F, FontStyle.Bold, GraphicsUnit.Point);
        DoubleBuffered = true;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = WindowBackground,
            Padding = new Padding(16, 14, 16, 10)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var headerPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty
        };
        headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        for (var row = 0; row < headerPanel.RowCount; row++)
        {
            headerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var titleLabel = new Label
        {
            AutoSize = true,
            ForeColor = PrimaryText,
            Font = new Font("Segoe UI Semibold", 14F, FontStyle.Bold, GraphicsUnit.Point),
            Margin = new Padding(0, 0, 0, 2),
            Text = "Clipboard history"
        };

        var searchPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Height = Math.Max(38, Font.Height + 16),
            BackColor = PanelBackground,
            Margin = Padding.Empty,
            Padding = new Padding(12, 8, 12, 6)
        };

        var filters = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = WindowBackground,
            Margin = new Padding(8, 0, 0, 0),
            WrapContents = false
        };
        foreach (var filter in new[] { "All", "Text", "Images" })
        {
            var button = new Button
            {
                Text = filter,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat,
                ForeColor = PrimaryText,
                BackColor = PanelBackground,
                Margin = new Padding(0, 0, 6, 0),
                Padding = new Padding(8, 4, 8, 4),
                UseVisualStyleBackColor = false,
                TabStop = true
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = CardSelectedBackground;
            button.FlatAppearance.MouseDownBackColor = CardSelectedBackground;
            button.Click += (_, _) => SelectFilter(filter);
            _filterButtons.Add(filter, button);
            filters.Controls.Add(button);
        }
        UpdateFilterButtons();

        var searchAndFilters = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 8)
        };
        searchAndFilters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        searchAndFilters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchAndFilters.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        searchAndFilters.Controls.Add(searchPanel, 0, 0);
        searchAndFilters.Controls.Add(filters, 1, 0);

        _statusLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = Math.Max(24, Font.Height + 4),
            AutoEllipsis = true,
            Margin = new Padding(0, 0, 0, 8),
            ForeColor = SecondaryText,
            Text = "Loading clipboard history..."
        };

        _searchTextBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            Dock = DockStyle.Fill,
            BackColor = PanelBackground,
            ForeColor = PrimaryText,
            PlaceholderText = "Search clipboard history",
            Enabled = false
        };

        _hintLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = WindowBackground,
            ForeColor = SecondaryText,
            Font = _detailFont,
            Margin = new Padding(0, 10, 0, 0),
            Text = "Click to paste   |   Image menu: more options   |   Esc: close"
        };

        _imageSetupPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = WindowBackground,
            Margin = new Padding(0, 8, 0, 0),
            Visible = false,
            WrapContents = true
        };
        var imageSetupButton = new Button
        {
            Text = "Configure image sync...",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlatStyle = FlatStyle.Flat,
            ForeColor = _theme.SelectedText,
            BackColor = CardSelectedBackground,
            Margin = Padding.Empty,
            Padding = new Padding(10, 4, 10, 4),
            UseVisualStyleBackColor = false
        };
        imageSetupButton.FlatAppearance.BorderSize = 0;
        imageSetupButton.Click += (_, _) => ImageSyncConfigurationRequested?.Invoke(this, EventArgs.Empty);
        _imageSetupPanel.Controls.Add(imageSetupButton);

        _itemsListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            BorderStyle = BorderStyle.None,
            BackColor = WindowBackground,
            ForeColor = PrimaryText,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = Math.Max(64, Font.Height * 2 + 22),
            Margin = Padding.Empty
        };

        _itemsListBox.MouseClick += ItemsListBox_MouseClick;
        _itemsListBox.KeyDown += ItemsListBox_KeyDown;
        _itemsListBox.DrawItem += ItemsListBox_DrawItem;
        _itemsListBox.FontChanged += (_, _) => UpdateItemMetrics();
        _searchTextBox.TextChanged += (_, _) => ApplyFilter();
        _searchTextBox.KeyDown += SearchTextBox_KeyDown;

        searchPanel.Controls.Add(_searchTextBox);
        headerPanel.Controls.Add(titleLabel, 0, 0);
        headerPanel.Controls.Add(_statusLabel, 0, 1);
        headerPanel.Controls.Add(searchAndFilters, 0, 2);

        root.Controls.Add(headerPanel, 0, 0);
        root.Controls.Add(_itemsListBox, 0, 1);
        root.Controls.Add(_imageSetupPanel, 0, 2);
        root.Controls.Add(_hintLabel, 0, 3);
        Controls.Add(root);
        FormClosed += (_, _) =>
        {
            _thumbnailCancellation.Cancel();
            foreach (var thumbnail in _thumbnails.Values)
            {
                thumbnail.Dispose();
            }
            _thumbnails.Clear();
        };
        ResumeLayout(true);
        UpdateItemMetrics();
    }

    public event EventHandler<ClipboardHistoryItemSelectedEventArgs>? ItemSelected;

    public event EventHandler? ImageSyncConfigurationRequested;

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _detailFont?.Dispose();
            _badgeFont?.Dispose();
        }
    }

    private void SelectFilter(string filter)
    {
        _kindFilter = filter;
        UpdateFilterButtons();
        UpdateImageSetupVisibility();
        ApplyFilter();
    }

    private void UpdateImageSetupVisibility()
        => _imageSetupPanel.Visible = _kindFilter == "Images" && _imageSyncEnabled == false;

    private async Task LoadImageSyncStateAsync()
    {
        if (_imageService is null)
        {
            return;
        }

        try
        {
            _imageSyncEnabled = await _imageService.IsEnabledAsync(_thumbnailCancellation.Token);
            if (!IsDisposed)
            {
                UpdateImageSetupVisibility();
                if (_kindFilter == "Images")
                {
                    ApplyFilter();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            _imageSyncUnavailable = true;
        }
    }

    private void UpdateFilterButtons()
    {
        foreach (var (filter, button) in _filterButtons)
        {
            var selected = filter == _kindFilter;
            button.BackColor = selected ? CardSelectedBackground : PanelBackground;
            button.ForeColor = selected ? _theme.SelectedText : SecondaryText;
            button.AccessibleDescription = selected ? "Selected filter" : "Filter clipboard history";
        }
    }

    public void ShowAtCursor(IWin32Window owner, Point? preferredLocation = null)
    {
        var target = preferredLocation ?? Cursor.Position;
        Location = target;
        Show(owner);
        Location = FitToWorkingArea(target, Size);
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

        _imageSyncUnavailable = result.ImageSyncUnavailable;
        _allItems.Clear();
        _itemsListBox.Items.Clear();
        if (!result.HasItems)
        {
            _searchTextBox.Enabled = false;
            _searchTextBox.Clear();
            _itemsListBox.Enabled = false;
            SetStatus(result.ImageSyncUnavailable
                ? "Image history is unavailable. Check image sync settings."
                : FormatNoItemsMessage(result));
            return;
        }

        foreach (var item in result.Items)
        {
            _allItems.Add(new PickerItem(item));
        }

        _searchTextBox.Enabled = true;
        _itemsListBox.Enabled = true;
        _listStatusText = result.ImageSyncUnavailable
            ? "Image history unavailable. Showing text history."
            : $"{_allItems.Count} item{(_allItems.Count == 1 ? "" : "s")} ready to paste";
        ApplyFilter();
        if (!_hasShownHistory)
        {
            _searchTextBox.Focus();
            _hasShownHistory = true;
        }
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
        SetStatus("The selected item could not be copied to the clipboard.");
    }

    public void ShowClipboardChanged()
        => SetStatus("Clipboard changed while loading. Your newer clipboard was preserved.");

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ApplyNativeTheme();
        BringPickerToFront();
        _ = LoadImageSyncStateAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyNativeTheme();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        UpdateItemMetrics();
        Invalidate(true);
    }

    private void UpdateItemMetrics()
    {
        var detailFont = new Font(_itemsListBox.Font.FontFamily, _itemsListBox.Font.SizeInPoints * 0.9F);
        if (_detailFont.Equals(detailFont))
        {
            detailFont.Dispose();
        }
        else
        {
            var previousDetailFont = _detailFont;
            _detailFont = detailFont;
            _hintLabel.Font = _detailFont;
            previousDetailFont.Dispose();
        }

        var previousBadgeFont = _badgeFont;
        _badgeFont = new Font(_itemsListBox.Font, FontStyle.Bold);
        _itemsListBox.ItemHeight = Math.Max(LogicalToDeviceUnits(64),
            _itemsListBox.Font.Height + _detailFont.Height + LogicalToDeviceUnits(22));
        previousBadgeFont.Dispose();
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
        else if ((e.KeyCode == Keys.Apps || (e.KeyCode == Keys.F10 && e.Shift))
            && _itemsListBox.SelectedItem is PickerItem { Item.Image: { } image })
        {
            var bounds = GetImageMenuBounds(_itemsListBox.GetItemRectangle(_itemsListBox.SelectedIndex));
            ShowImageMenu(image, new Point(bounds.Left, bounds.Bottom));
            e.Handled = true;
            e.SuppressKeyPress = true;
        }
    }

    private void ItemsListBox_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right))
        {
            return;
        }

        var clickedIndex = _itemsListBox.IndexFromPoint(e.Location);
        if (clickedIndex == ListBox.NoMatches)
        {
            return;
        }

        _itemsListBox.SelectedIndex = clickedIndex;
        if (_itemsListBox.SelectedItem is PickerItem { Item.Image: { } image }
            && (e.Button == MouseButtons.Right
                || GetImageMenuBounds(_itemsListBox.GetItemRectangle(clickedIndex)).Contains(e.Location)))
        {
            ShowImageMenu(image, e.Location);
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            SelectCurrentItem();
        }
    }

    private ContextMenuStrip ShowImageMenu(ImageClip image, Point location)
    {
        var menu = CreateImageMenu(image);
        // WinForms finishes closing the menu before invoking the clicked item's handler.
        menu.Closed += (_, _) => menu.BeginInvoke(new Action(menu.Dispose));
        menu.Show(_itemsListBox, location);
        return menu;
    }

    private ContextMenuStrip CreateImageMenu(ImageClip image)
    {
        var menu = new ContextMenuStrip();
        if (image.IsFile)
        {
            menu.Items.Add("Paste file", null, (_, _) => SelectCurrentItem(ClipboardHistoryAction.PasteFile));
        }
        menu.Items.Add("Paste image", null, (_, _) => SelectCurrentItem(ClipboardHistoryAction.PasteImage));
        menu.Items.Add("Paste temporary path", null, (_, _) => SelectCurrentItem(ClipboardHistoryAction.PastePath));
        menu.Items.Add("Save as...", null, (_, _) => SelectCurrentItem(ClipboardHistoryAction.SaveAs));
        return menu;
    }

    private Rectangle GetImageMenuBounds(Rectangle itemBounds)
    {
        var cardBounds = Rectangle.Inflate(itemBounds, 0, -LogicalToDeviceUnits(4));
        var size = Math.Min(cardBounds.Height - LogicalToDeviceUnits(8),
            Math.Max(LogicalToDeviceUnits(32), Font.Height + LogicalToDeviceUnits(10)));
        return new Rectangle(cardBounds.Right - size - LogicalToDeviceUnits(4),
            cardBounds.Top + (cardBounds.Height - size) / 2, size, size);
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

    private void SelectCurrentItem(ClipboardHistoryAction action = ClipboardHistoryAction.Default)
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
            new ClipboardHistoryItemSelectedEventArgs(pickerItem.Item, action));
    }

    private void ApplyFilter()
    {
        if (!_searchTextBox.Enabled && _allItems.Count == 0)
        {
            if (_kindFilter == "Images" && _imageSyncEnabled == false)
            {
                SetStatus("Image sync is off. Configure it to save copied images.");
            }
            return;
        }

        var query = _searchTextBox.Text.Trim();
        var selectedItem = _itemsListBox.SelectedItem as PickerItem;
        _itemsListBox.BeginUpdate();
        try
        {
            _itemsListBox.Items.Clear();
            foreach (var item in _allItems)
            {
                if ((_kindFilter == "All"
                    || (_kindFilter == "Text" && item.Item.Image is null)
                    || (_kindFilter == "Images" && item.Item.Image is not null))
                    && item.Matches(query))
                {
                    _itemsListBox.Items.Add(item);
                }
            }

            if (_itemsListBox.Items.Count > 0)
            {
                var previousIndex = selectedItem is null ? -1 : _itemsListBox.Items.IndexOf(selectedItem);
                _itemsListBox.SelectedIndex = previousIndex;
                SetStatus(_listStatusText);
            }
            else if (_allItems.Count > 0)
            {
                SetStatus(_kindFilter == "Images" && _imageSyncEnabled == false
                    ? "Image sync is off. Configure it to save copied images."
                    : _kindFilter == "Images" && _imageSyncUnavailable
                        ? "Image history is unavailable. Check image sync settings."
                        : "No matching clipboard items.");
            }
        }
        finally
        {
            _itemsListBox.EndUpdate();
        }
    }

    private void ItemsListBox_DrawItem(object? sender, DrawItemEventArgs e)
    {
        using (var backgroundBrush = new SolidBrush(WindowBackground))
        {
            e.Graphics.FillRectangle(backgroundBrush, e.Bounds);
        }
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
        var cardBounds = Rectangle.Inflate(e.Bounds, 0, -LogicalToDeviceUnits(4));
        var cardColor = isSelected ? CardSelectedBackground : CardBackground;
        using (var cardPath = CreateRoundedRectangle(cardBounds, LogicalToDeviceUnits(10)))
        using (var cardBrush = new SolidBrush(cardColor))
        {
            e.Graphics.FillPath(cardBrush, cardPath);
        }

        if (isSelected)
        {
            using var accentBrush = new SolidBrush(_theme.SelectedText);
            e.Graphics.FillRectangle(accentBrush, cardBounds.Left, cardBounds.Top + LogicalToDeviceUnits(10),
                LogicalToDeviceUnits(3), cardBounds.Height - LogicalToDeviceUnits(20));
        }

        var tileSize = Math.Min(LogicalToDeviceUnits(42), cardBounds.Height - LogicalToDeviceUnits(16));
        var tileBounds = new Rectangle(cardBounds.Left + LogicalToDeviceUnits(12),
            cardBounds.Top + (cardBounds.Height - tileSize) / 2, tileSize, tileSize);
        using (var tilePath = CreateRoundedRectangle(tileBounds, LogicalToDeviceUnits(7)))
        using (var tileBrush = new SolidBrush(PanelBackground))
        {
            e.Graphics.FillPath(tileBrush, tilePath);
        }

        if (item.Item.Image is { } clip && _thumbnails.TryGetValue(clip.Id, out var thumbnail))
        {
            var scale = Math.Min((float)tileBounds.Width / thumbnail.Width, (float)tileBounds.Height / thumbnail.Height);
            var width = Math.Max(1, (int)(thumbnail.Width * scale));
            var height = Math.Max(1, (int)(thumbnail.Height * scale));
            e.Graphics.DrawImage(thumbnail, new Rectangle(
                tileBounds.Left + (tileBounds.Width - width) / 2,
                tileBounds.Top + (tileBounds.Height - height) / 2,
                width, height));
        }
        else
        {
            TextRenderer.DrawText(e.Graphics, item.Item.Image is null ? "T" : "IMG", _badgeFont,
                tileBounds, AccentText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (item.Item.Image is { } pendingClip && _imageService is not null
                && !_thumbnailFailed.Contains(pendingClip.Id))
            {
                _ = LoadThumbnailsAsync([item.Item], _thumbnailCancellation.Token);
            }
        }

        var contentLeft = tileBounds.Right + LogicalToDeviceUnits(12);
        var contentRight = cardBounds.Right - LogicalToDeviceUnits(12);
        if (item.Item.Image is not null)
        {
            var menuBounds = GetImageMenuBounds(e.Bounds);
            contentRight = menuBounds.Left - LogicalToDeviceUnits(8);
            using var menuPath = CreateRoundedRectangle(menuBounds, LogicalToDeviceUnits(6));
            using var menuBackground = new SolidBrush(PanelBackground);
            using var menuDots = new SolidBrush(PrimaryText);
            e.Graphics.FillPath(menuBackground, menuPath);
            var diameter = Math.Clamp(Font.Height / 7, LogicalToDeviceUnits(3), LogicalToDeviceUnits(5));
            var centerX = menuBounds.Left + (menuBounds.Width - diameter) / 2;
            var centerY = menuBounds.Top + (menuBounds.Height - diameter) / 2;
            for (var offset = -1; offset <= 1; offset++)
            {
                e.Graphics.FillEllipse(menuDots, centerX,
                    centerY + offset * (diameter + LogicalToDeviceUnits(2)), diameter, diameter);
            }
        }

        var timeWidth = Math.Min(Math.Max(0, contentRight - contentLeft),
            Math.Max(LogicalToDeviceUnits(64), TextRenderer.MeasureText(item.LocalTime, _detailFont).Width));
        var timeBounds = new Rectangle(contentRight - timeWidth, cardBounds.Top + LogicalToDeviceUnits(9),
            timeWidth, Font.Height + LogicalToDeviceUnits(4));
        var contentWidth = Math.Max(0, timeBounds.Left - contentLeft - LogicalToDeviceUnits(8));
        var previewBounds = new Rectangle(contentLeft, cardBounds.Top + LogicalToDeviceUnits(8),
            contentWidth, Font.Height + LogicalToDeviceUnits(6));
        var detailBounds = new Rectangle(contentLeft, cardBounds.Top + cardBounds.Height / 2,
            Math.Max(0, contentRight - contentLeft), _detailFont.Height + LogicalToDeviceUnits(6));
        TextRenderer.DrawText(
            e.Graphics,
            item.Preview,
            Font,
            previewBounds,
            isSelected ? _theme.SelectedText : PrimaryText,
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(
            e.Graphics,
            item.Detail,
            _detailFont,
            detailBounds,
            isSelected ? _theme.SelectedSecondaryText : SecondaryText,
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(
            e.Graphics,
            item.LocalTime,
            _detailFont,
            timeBounds,
            isSelected ? _theme.SelectedSecondaryText : SecondaryText,
            TextFormatFlags.SingleLine | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        if (isSelected && _itemsListBox.Focused && (e.State & DrawItemState.Focus) != 0)
        {
            e.DrawFocusRectangle();
        }
    }

    private void SetStatus(string text) => _statusLabel.Text = text;

    private async Task LoadThumbnailsAsync(IReadOnlyList<ClipboardHistoryItem> items, CancellationToken cancellationToken)
    {
        if (_imageService is null)
        {
            return;
        }

        foreach (var clip in items.Where(static item => item.Image is not null).Select(static item => item.Image!).Take(5))
        {
            if (cancellationToken.IsCancellationRequested || IsDisposed)
            {
                return;
            }
            if (_thumbnails.ContainsKey(clip.Id) || !_thumbnailPending.Add(clip.Id))
            {
                continue;
            }

            try
            {
                await _thumbnailGate.WaitAsync(cancellationToken);
                byte[] bytes;
                try
                {
                    bytes = await _imageService.DownloadAsync(clip, cancellationToken);
                }
                finally
                {
                    _thumbnailGate.Release();
                }
                var thumbnail = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(bytes, writable: false);
                    using var image = Image.FromStream(stream);
                    var scale = Math.Min(48F / image.Width, 48F / image.Height);
                    return image.GetThumbnailImage(
                        Math.Max(1, (int)(image.Width * scale)),
                        Math.Max(1, (int)(image.Height * scale)),
                        null,
                        IntPtr.Zero);
                }, cancellationToken);
                if (cancellationToken.IsCancellationRequested || IsDisposed)
                {
                    thumbnail.Dispose();
                    return;
                }

                if (!_thumbnails.TryAdd(clip.Id, thumbnail))
                {
                    thumbnail.Dispose();
                }
                _itemsListBox.Invalidate();
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                _thumbnailFailed.Add(clip.Id);
            }
            finally
            {
                _thumbnailPending.Remove(clip.Id);
            }
        }
    }

    private void ApplyNativeTheme()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        var enabled = _theme.DarkTitleBar ? 1 : 0;
        _ = DwmSetWindowAttribute(
            Handle,
            DwmWindowAttributeUseImmersiveDarkMode,
            ref enabled,
            Marshal.SizeOf<int>());
        var nativeTheme = _theme.DarkTitleBar ? DarkModeExplorerTheme : null;
        _ = SetWindowTheme(Handle, nativeTheme, null);

        if (_itemsListBox.IsHandleCreated)
        {
            _ = SetWindowTheme(_itemsListBox.Handle, nativeTheme, null);
        }

        if (_searchTextBox.IsHandleCreated)
        {
            _ = SetWindowTheme(_searchTextBox.Handle, nativeTheme, null);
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
            Preview = (item.Image is null ? item.Text : (item.Image.IsFile ? item.Image.FileName : "Screenshot"))
                .ReplaceLineEndings(" ")
                .Replace('\t', ' ')
                .Trim();
            if (Preview.Length > 140)
            {
                Preview = string.Concat(Preview.AsSpan(0, 139), "...");
            }

            LocalTime = item.CreatedUtc.ToLocalTime().ToString("HH:mm:ss");
            Detail = item.Image is { } image
                ? $"{(image.IsFile ? "Image file" : "Image")} | {image.Width} x {image.Height} | {FormatSize(image.ByteLength)}"
                : $"Text | {FormatSize(item.TextByteLength)} | {item.CreatedUtc.ToLocalTime():dd MMM yyyy}";
        }

        public ClipboardHistoryItem Item { get; }

        public string Preview { get; }

        public string LocalTime { get; }

        public string Detail { get; }

        public bool Matches(string query)
            => string.IsNullOrWhiteSpace(query)
                || Preview.Contains(query, StringComparison.OrdinalIgnoreCase)
                || Item.Text.Contains(query, StringComparison.OrdinalIgnoreCase);

        public override string ToString() => $"{LocalTime}  {Preview}  ({Item.TextByteLength} bytes)";

        private static string FormatSize(long bytes) => bytes switch
        {
            >= 1024 * 1024 => $"{bytes / (1024d * 1024):0.#} MiB",
            >= 1024 => $"{bytes / 1024d:0.#} KiB",
            _ => $"{bytes} B"
        };
    }
}

internal sealed class ClipboardHistoryItemSelectedEventArgs : EventArgs
{
    public ClipboardHistoryItemSelectedEventArgs(ClipboardHistoryItem item, ClipboardHistoryAction action = ClipboardHistoryAction.Default)
    {
        Item = item;
        Action = action;
    }

    public ClipboardHistoryItem Item { get; }

    public ClipboardHistoryAction Action { get; }
}

internal enum ClipboardHistoryAction
{
    Default,
    PasteImage,
    PasteFile,
    PastePath,
    SaveAs
}
