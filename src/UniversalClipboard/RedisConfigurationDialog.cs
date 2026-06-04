using System.Drawing;
using System.Windows.Forms;
using UniversalClipboard.Configuration;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;

namespace UniversalClipboard;

internal sealed class RedisConfigurationDialog : Form
{
    private static readonly TimeSpan ConnectionCheckTimeout = TimeSpan.FromSeconds(10);
    private readonly RedisConfigurationPresenter _presenter;
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly TextBox _syncNamespaceTextBox;
    private readonly TextBox _redisEndpointTextBox;
    private readonly TextBox _redisAccessKeyTextBox;
    private readonly TextBox _historyHotkeyTextBox;
    private readonly Button _populateFromConnectionStringButton;
    private readonly Label _statusLabel;
    private readonly Button _checkReadButton;
    private readonly Button _checkWriteButton;
    private readonly Button _saveButton;
    private readonly Button _cancelButton;
    private bool _formClosed;

    public RedisConfigurationDialog(RedisConfigurationPresenter presenter)
    {
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));

        Text = "UniversalClipboard Redis Configuration";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 320);
        AutoScaleMode = AutoScaleMode.Dpi;

        _syncNamespaceTextBox = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = "phase1a"
        };
        _redisEndpointTextBox = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = "example.redis.cache.windows.net:6380 or full Redis connection string"
        };
        _redisAccessKeyTextBox = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = "Redis access key",
            UseSystemPasswordChar = true
        };
        _historyHotkeyTextBox = new TextBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            PlaceholderText = AppConfigDefaults.HistoryHotkey
        };
        _populateFromConnectionStringButton = new Button
        {
            AutoSize = true,
            Text = "Populate"
        };
        _statusLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            ForeColor = SystemColors.ControlText,
            Text = "Paste a full Redis connection string into the endpoint field and click Populate, or enter endpoint and key separately. The access key is stored securely and never written to JSON."
        };
        _saveButton = new Button
        {
            AutoSize = true,
            Text = "Save"
        };
        _checkReadButton = new Button
        {
            AutoSize = true,
            Text = "Check read"
        };
        _checkWriteButton = new Button
        {
            AutoSize = true,
            Text = "Check write"
        };
        _cancelButton = new Button
        {
            AutoSize = true,
            DialogResult = DialogResult.Cancel,
            Text = "Cancel"
        };

        _saveButton.Click += SaveButton_Click;
        _checkReadButton.Click += CheckReadButton_Click;
        _checkWriteButton.Click += CheckWriteButton_Click;
        _populateFromConnectionStringButton.Click += PopulateFromConnectionStringButton_Click;

        AcceptButton = _saveButton;
        CancelButton = _cancelButton;
        Controls.Add(BuildLayout());
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await LoadExistingConfigAsync().ConfigureAwait(true);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _formClosed = true;
        _lifetimeCancellation.Cancel();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lifetimeCancellation.Dispose();
        }

        base.Dispose(disposing);
    }

    private Control BuildLayout()
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            RowCount = 6
        };

        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));

        layout.Controls.Add(CreateFieldLabel("Sync namespace"), 0, 0);
        layout.Controls.Add(_syncNamespaceTextBox, 1, 0);
        layout.Controls.Add(CreateFieldLabel("Redis endpoint / connection string"), 0, 1);
        layout.Controls.Add(BuildEndpointInput(), 1, 1);
        layout.Controls.Add(CreateFieldLabel("Redis access key"), 0, 2);
        layout.Controls.Add(_redisAccessKeyTextBox, 1, 2);
        layout.Controls.Add(CreateFieldLabel("History hotkey"), 0, 3);
        layout.Controls.Add(_historyHotkeyTextBox, 1, 3);
        layout.Controls.Add(_statusLabel, 0, 4);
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
        buttons.Controls.Add(_checkWriteButton);
        buttons.Controls.Add(_checkReadButton);
        layout.Controls.Add(buttons, 0, 5);
        layout.SetColumnSpan(buttons, 2);

        return layout;
    }

    private async Task LoadExistingConfigAsync()
    {
        SetBusy(true);
        try
        {
            var state = await _presenter.LoadAsync().ConfigureAwait(true);
            _syncNamespaceTextBox.Text = state.SyncNamespace;
            _redisEndpointTextBox.Text = state.RedisEndpoint;
            _historyHotkeyTextBox.Text = state.HistoryHotkey;
            _statusLabel.ForeColor = SystemColors.ControlText;
            _statusLabel.Text = string.IsNullOrWhiteSpace(state.SyncNamespace)
                ? "Paste a full Redis connection string into the endpoint field and click Populate, or enter endpoint and key separately. The access key is stored securely and never written to JSON."
                : "Existing non-secret config loaded. Re-enter the Redis access key to save and enable uploads.";
        }
        catch
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Configuration could not be loaded. Enter Redis settings to replace it.";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void SaveButton_Click(object? sender, EventArgs e)
    {
        SetBusy(true);
        try
        {
            var result = await _presenter.SaveAsync(new RedisConfigurationInput(
                _syncNamespaceTextBox.Text,
                _redisEndpointTextBox.Text,
                _redisAccessKeyTextBox.Text,
                _historyHotkeyTextBox.Text)).ConfigureAwait(true);

            if (!result.Succeeded)
            {
                ShowValidationErrors(result.Errors);
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (AppConfigValidationException exception)
        {
            ShowValidationErrors(exception.Result.Issues.Select(static issue => issue.Message).ToArray());
        }
        catch (SecretStoreException)
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Configuration could not be saved because the Redis access key could not be stored securely. Check Windows Credential Manager or DPAPI access and try again.";
        }
        catch (UnauthorizedAccessException)
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Configuration could not be saved because the app cannot write to its local config folder.";
        }
        catch (IOException)
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Configuration could not be saved because the local config file could not be written.";
        }
        catch
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Configuration could not be saved. Check the values and try again.";
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private async void CheckReadButton_Click(object? sender, EventArgs e)
    {
        await CheckConnectionAsync(
            static (presenter, input, cancellationToken) =>
                presenter.CheckReadAsync(input, cancellationToken)).ConfigureAwait(true);
    }

    private async void CheckWriteButton_Click(object? sender, EventArgs e)
    {
        await CheckConnectionAsync(
            static (presenter, input, cancellationToken) =>
                presenter.CheckWriteAsync(input, cancellationToken)).ConfigureAwait(true);
    }

    private void PopulateFromConnectionStringButton_Click(object? sender, EventArgs e)
    {
        var result = RedisConfigurationPresenter.PopulateFromConnectionString(
            _redisEndpointTextBox.Text,
            _syncNamespaceTextBox.Text);
        if (!result.Succeeded)
        {
            ShowValidationErrors(result.Errors);
            return;
        }

        _syncNamespaceTextBox.Text = result.SyncNamespace;
        _redisEndpointTextBox.Text = result.RedisEndpoint;
        if (!string.IsNullOrWhiteSpace(result.RedisAccessKey))
        {
            _redisAccessKeyTextBox.Text = result.RedisAccessKey;
        }

        _statusLabel.ForeColor = SystemColors.ControlText;
        _statusLabel.Text = "Connection string parsed. Endpoint and access key were populated; the key will be stored securely on Save.";
    }

    private void ShowValidationErrors(IReadOnlyList<string> errors)
    {
        _statusLabel.ForeColor = Color.Firebrick;
        _statusLabel.Text = string.Join(Environment.NewLine, errors);
    }

    private async Task CheckConnectionAsync(
        Func<RedisConfigurationPresenter, RedisConfigurationInput, CancellationToken, ValueTask<RedisConnectionCheckResult>> checkAsync)
    {
        SetBusy(true);
        try
        {
            using var timeoutCancellation = CancellationTokenSource
                .CreateLinkedTokenSource(_lifetimeCancellation.Token);
            timeoutCancellation.CancelAfter(ConnectionCheckTimeout);

            var result = await checkAsync(
                    _presenter,
                    CurrentInput(),
                    timeoutCancellation.Token)
                .ConfigureAwait(true);

            ShowConnectionCheckResult(result);
        }
        catch (OperationCanceledException)
        {
            if (!_formClosed)
            {
                _statusLabel.ForeColor = Color.Firebrick;
                _statusLabel.Text = "Redis connection check timed out. Verify the endpoint and network access.";
            }
        }
        catch
        {
            _statusLabel.ForeColor = Color.Firebrick;
            _statusLabel.Text = "Redis connection check failed. Verify the endpoint, network access, TLS, and access key.";
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }
    }

    private RedisConfigurationInput CurrentInput() => new(
        _syncNamespaceTextBox.Text,
        _redisEndpointTextBox.Text,
        _redisAccessKeyTextBox.Text,
        _historyHotkeyTextBox.Text);

    private void ShowConnectionCheckResult(RedisConnectionCheckResult result)
    {
        if (!result.Succeeded)
        {
            ShowValidationErrors(result.Errors);
            return;
        }

        _statusLabel.ForeColor = Color.ForestGreen;
        _statusLabel.Text = result.Kind == RedisConnectionCheckKind.Read
            ? $"Redis read check succeeded for {result.SafeEndpoint}. No clipboard content was read."
            : $"Redis write check succeeded for {result.SafeEndpoint}. A temporary non-secret sorted-set probe was removed.";
    }

    private void SetBusy(bool busy)
    {
        UseWaitCursor = busy;
        _syncNamespaceTextBox.Enabled = !busy;
        _redisEndpointTextBox.Enabled = !busy;
        _redisAccessKeyTextBox.Enabled = !busy;
        _historyHotkeyTextBox.Enabled = !busy;
        _populateFromConnectionStringButton.Enabled = !busy;
        _checkReadButton.Enabled = !busy;
        _checkWriteButton.Enabled = !busy;
        _saveButton.Enabled = !busy;
        _cancelButton.Enabled = !busy;
    }

    private Control BuildEndpointInput()
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            RowCount = 1
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(_redisEndpointTextBox, 0, 0);
        layout.Controls.Add(_populateFromConnectionStringButton, 1, 0);
        return layout;
    }

    private static Label CreateFieldLabel(string text) => new()
    {
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Text = text
    };
}
