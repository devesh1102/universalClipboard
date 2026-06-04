using System.Drawing;
using System.Windows.Forms;
using UniversalClipboard.Configuration;
using UniversalClipboard.Hotkeys;

namespace UniversalClipboard;

internal sealed class HotkeyConfigurationDialog : Form
{
    private readonly IAppConfigStore _configStore;
    private readonly TextBox _hotkeyTextBox;
    private readonly Label _statusLabel;
    private readonly Button _saveButton;
    private readonly Button _cancelButton;
    private AppConfig? _config;

    public HotkeyConfigurationDialog(IAppConfigStore configStore)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));

        Text = "UniversalClipboard Hotkey";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 155);
        AutoScaleMode = AutoScaleMode.Dpi;

        _hotkeyTextBox = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = AppConfigDefaults.HistoryHotkey
        };
        _statusLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            Text = "Use a modifier plus a key, for example Alt+V or Ctrl+Shift+V."
        };
        _saveButton = new Button
        {
            AutoSize = true,
            Text = "Save"
        };
        _cancelButton = new Button
        {
            AutoSize = true,
            DialogResult = DialogResult.Cancel,
            Text = "Cancel"
        };

        _saveButton.Click += SaveButton_Click;
        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
        Controls.Add(BuildLayout());
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await LoadConfigAsync().ConfigureAwait(true);
    }

    private Control BuildLayout()
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            RowCount = 3
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));

        layout.Controls.Add(CreateFieldLabel("History hotkey"), 0, 0);
        layout.Controls.Add(_hotkeyTextBox, 1, 0);
        layout.Controls.Add(_statusLabel, 0, 1);
        layout.SetColumnSpan(_statusLabel, 2);

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        buttons.Controls.Add(_cancelButton);
        buttons.Controls.Add(_saveButton);
        layout.Controls.Add(buttons, 0, 2);
        layout.SetColumnSpan(buttons, 2);

        return layout;
    }

    private async Task LoadConfigAsync()
    {
        SetBusy(true);
        try
        {
            _config = await _configStore.LoadAsync().ConfigureAwait(true);
            _hotkeyTextBox.Text = KeyboardHotkey.NormalizeOrDefault(_config?.HistoryHotkey);
            if (_config is null)
            {
                _statusLabel.ForeColor = Color.Firebrick;
                _statusLabel.Text = "Configure Redis first, then save a custom hotkey.";
                _saveButton.Enabled = false;
            }
        }
        catch
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Hotkey settings could not be loaded. Configure Redis first.";
            _saveButton.Enabled = false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void SaveButton_Click(object? sender, EventArgs e)
    {
        if (_config is null)
        {
            return;
        }

        if (!KeyboardHotkey.TryParse(_hotkeyTextBox.Text, out var hotkey) || hotkey is null)
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Hotkey must include at least one modifier and one key, for example Alt+V.";
            return;
        }

        SetBusy(true);
        try
        {
            await _configStore
                .SaveAsync(_config with { HistoryHotkey = hotkey.ToString() })
                .ConfigureAwait(true);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Hotkey could not be saved. Check app configuration and try again.";
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy)
    {
        UseWaitCursor = busy;
        _hotkeyTextBox.Enabled = !busy && _config is not null;
        _saveButton.Enabled = !busy && _config is not null;
        _cancelButton.Enabled = !busy;
    }

    private static Label CreateFieldLabel(string text) => new()
    {
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Text = text
    };
}
