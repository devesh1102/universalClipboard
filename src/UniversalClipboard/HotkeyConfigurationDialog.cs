using System.Drawing;
using System.Windows.Forms;
using UniversalClipboard.Configuration;
using UniversalClipboard.Hotkeys;

namespace UniversalClipboard;

internal sealed class HotkeyConfigurationDialog : DpiAwareForm
{
    private readonly IAppConfigStore _configStore;
    private readonly TextBox _hotkeyTextBox;
    private readonly Label _statusLabel;
    private readonly Button _saveButton;
    private readonly Button _cancelButton;
    private AppConfig? _config;

    public HotkeyConfigurationDialog(IAppConfigStore configStore)
        : base(new Size(420, 180), centerOnCursor: true)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));

        Text = "UniversalClipboard Hotkey";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;

        _hotkeyTextBox = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = AppConfigDefaults.HistoryHotkey
        };
        _statusLabel = new Label
        {
            AutoSize = true,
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
        ResumeLayout(true);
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
            RowCount = 2
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(CreateFieldLabel("History hotkey"), 0, 0);
        layout.Controls.Add(_hotkeyTextBox, 1, 0);
        layout.Controls.Add(_statusLabel, 0, 1);
        layout.SetColumnSpan(_statusLabel, 2);

        return CreateSettingsLayout(layout, _cancelButton, _saveButton);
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
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = new Padding(3, 6, 12, 6),
        Text = text
    };
}
