using UniversalClipboard.Images;
using UniversalClipboard.Secrets;

namespace UniversalClipboard;

internal sealed class ImageSyncConfigurationDialog : DpiAwareForm
{
    private readonly ImageSyncSettingsStore _settingsStore;
    private readonly ImageSyncConfigurationService _configurationService;
    private readonly CheckBox _enabled;
    private readonly TextBox _connectionString;
    private readonly TextBox _containerName;
    private readonly NumericUpDown _limit;
    private readonly NumericUpDown _maxSize;
    private readonly NumericUpDown _retention;
    private readonly Label _status;
    private ImageSyncSettings _settings = new();

    public ImageSyncConfigurationDialog(ImageSyncSettingsStore settingsStore, ISecretStore secretStore)
        : base(new Size(560, 420), centerOnCursor: true)
    {
        _settingsStore = settingsStore;
        _configurationService = new ImageSyncConfigurationService(settingsStore, secretStore);
        Text = "Configure image sync";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 8,
            AutoSize = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < layout.RowCount; row++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        _enabled = new CheckBox { Text = "Enable image sync", AutoSize = true };
        _connectionString = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
        _containerName = new TextBox { Dock = DockStyle.Fill };
        _limit = new NumericUpDown { Minimum = 1, Maximum = 100, Value = 5 };
        _maxSize = new NumericUpDown { Minimum = 1, Maximum = 50, Value = 10 };
        _retention = new NumericUpDown { Minimum = 1, Maximum = 365, Value = 30 };
        _status = new Label { AutoSize = true, Dock = DockStyle.Fill };
        var save = new Button { Text = "Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        layout.Controls.Add(_enabled, 1, 0);
        AddRow(layout, 1, "Connection string", _connectionString);
        AddRow(layout, 2, "Container name", _containerName);
        AddRow(layout, 3, "History items", _limit);
        AddRow(layout, 4, "Max image size (MiB)", _maxSize);
        AddRow(layout, 5, "Retention (days)", _retention);
        layout.Controls.Add(new Label
        {
            Text = "Blank container: universalclipboard-images (created if needed). Blank credential keeps the saved one. Container SAS URLs are also supported.",
            AutoSize = true,
            Dock = DockStyle.Fill
        }, 0, 6);
        layout.SetColumnSpan(layout.GetControlFromPosition(0, 6)!, 2);
        layout.Controls.Add(_status, 0, 7);
        layout.SetColumnSpan(_status, 2);
        Controls.Add(CreateSettingsLayout(layout, cancel, save));
        CancelButton = cancel;
        save.Click += async (_, _) =>
        {
            save.Enabled = false;
            try
            {
                await SaveAsync();
            }
            finally
            {
                if (!save.IsDisposed)
                {
                    save.Enabled = true;
                }
            }
        };
        Shown += async (_, _) => await LoadSettingsAsync();
        ResumeLayout(true);
    }

    private static void AddRow(TableLayoutPanel layout, int row, string label, Control control)
    {
        layout.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(3, 6, 12, 6)
        }, 0, row);
        layout.Controls.Add(control, 1, row);
    }

    private async Task LoadSettingsAsync()
    {
        try
        {
            _settings = await _settingsStore.LoadAsync();
            _enabled.Checked = _settings.Enabled;
            _containerName.Text = _settings.ContainerName;
            _limit.Value = _settings.HistoryLimit;
            _maxSize.Value = Math.Clamp(_settings.MaxImageBytes / (1024 * 1024), 1, 50);
            _retention.Value = _settings.RetentionDays;
        }
        catch
        {
            _status.Text = "Unable to load image settings.";
        }
    }

    private async Task SaveAsync()
    {
        try
        {
            var input = _connectionString.Text.Trim();
            var containerName = _containerName.Text.Trim();
            if (!string.IsNullOrEmpty(containerName) && !ImageSyncSettings.IsValidContainerName(containerName))
            {
                _status.Text = "Enter a valid lowercase Azure Blob container name.";
                return;
            }

            var settings = _settings with
            {
                Enabled = _enabled.Checked,
                ContainerName = containerName,
                HistoryLimit = (int)_limit.Value,
                MaxImageBytes = (int)_maxSize.Value * 1024 * 1024,
                RetentionDays = (int)_retention.Value
            };
            await _configurationService.SaveAsync(settings, input);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (InvalidDataException)
        {
            _status.Text = "Enter an HTTPS connection string and container name, or a container SAS URL.";
        }
        catch (ImageContainerProvisionException)
        {
            _status.Text = "Unable to create the default container. Check storage permissions and network access.";
        }
        catch
        {
            _status.Text = "Unable to save image settings.";
        }
    }
}
