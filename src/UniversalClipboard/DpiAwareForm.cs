namespace UniversalClipboard;

internal class DpiAwareForm : Form
{
    private readonly Size _logicalClientSize;
    private readonly bool _centerOnCursor;

    protected DpiAwareForm(Size logicalClientSize, bool centerOnCursor = false)
    {
        _logicalClientSize = logicalClientSize;
        _centerOnCursor = centerOnCursor;
        // Keep the 96-DPI baseline until the derived form has added all its controls.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = logicalClientSize;
        if (centerOnCursor)
        {
            StartPosition = FormStartPosition.Manual;
            Location = Screen.FromPoint(Cursor.Position).WorkingArea.Location;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ClientSize = LogicalToDeviceUnits(_logicalClientSize);
        var area = Screen.FromControl(this).WorkingArea;
        FitToWorkingArea(area);
        if (_centerOnCursor)
        {
            Location = new Point(
                area.Left + (area.Width - Width) / 2,
                area.Top + (area.Height - Height) / 2);
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (!e.Cancel)
        {
            ClientSize = LogicalToDeviceUnits(_logicalClientSize);
            FitToWorkingArea(Screen.FromRectangle(e.SuggestedRectangle).WorkingArea);
        }
    }

    internal void FitToWorkingArea(Rectangle area)
    {
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Location = new Point(
            Math.Clamp(Left, area.Left, area.Right - Width),
            Math.Clamp(Top, area.Top, area.Bottom - Height));
    }

    protected static Control CreateSettingsLayout(TableLayoutPanel content, params Button[] buttons)
    {
        content.AutoSize = true;
        content.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        content.Dock = DockStyle.Top;
        content.Padding = Padding.Empty;
        content.Margin = Padding.Empty;

        var viewport = new Panel
        {
            AutoScroll = true,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        viewport.Controls.Add(content);

        var buttonBar = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = true,
            Margin = new Padding(0, 8, 0, 0)
        };
        buttonBar.Controls.AddRange(buttons);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(12)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(viewport, 0, 0);
        root.Controls.Add(buttonBar, 0, 1);
        return root;
    }
}
