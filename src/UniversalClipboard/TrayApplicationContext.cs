using System;
using System.Drawing;
using System.Windows.Forms;
using UniversalClipboard.Clipboard;
using UniversalClipboard.Configuration;
using UniversalClipboard.Hashing;
using UniversalClipboard.Hotkeys;
using UniversalClipboard.Pasting;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using UniversalClipboard.Status;
using UniversalClipboard.SystemServices;
using UniversalClipboard.Uploads;

namespace UniversalClipboard;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly ClipboardShellForm _shellForm;
    private readonly IClipboardMonitor _clipboardMonitor;
    private readonly IAppConfigStore _appConfigStore;
    private readonly ISecretStore _secretStore;
    private readonly IClock _clock;
    private readonly InMemoryAppStatusStore _statusStore;
    private readonly IClipboardUploadOrchestrator _uploadOrchestrator;
    private readonly IClipboardPasteOrchestrator _pasteOrchestrator;
    private readonly IClipboardTextWriter _clipboardTextWriter;
    private readonly ClipboardUploadSuppressionTracker _uploadSuppressionTracker;
    private readonly GlobalHotkey _historyHotkey;
    private readonly CancellationTokenSource _shutdownCancellation = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusMenuItem;
    private readonly ToolStripMenuItem _openHistoryMenuItem;
    private readonly ToolStripMenuItem _configureHotkeyMenuItem;
    private readonly ToolStripMenuItem _pauseResumeUploadsMenuItem;
    private ClipboardHistoryPickerForm? _historyPickerForm;
    private bool _clipboardUploadReady;
    private bool _redisReadReady;
    private bool _historyLoadInProgress;

    public TrayApplicationContext()
    {
        _shellForm = new ClipboardShellForm();
        _ = _shellForm.Handle;
        _clipboardMonitor = new WinFormsClipboardMonitor(_shellForm, new WinFormsClipboardTextReader());
        _appConfigStore = new JsonAppConfigStore();
        _secretStore = new WindowsSecretStore();
        _clock = new SystemClock();
        var hashProvider = new Sha256ClipHashProvider();
        _statusStore = new InMemoryAppStatusStore(
            SafeStatusUpdate.ForState(AppStatusState.NotConfigured, _clock.UtcNow));
        _uploadOrchestrator = new ClipboardUploadOrchestrator(
            _appConfigStore,
            new RedisConnectionOptionsFactory(_secretStore),
            new RedisClipUploadClient(),
            new InMemoryClipboardUploadDeduplicationTracker(),
            hashProvider,
            new TimestampClipIdGenerator(),
            _clock,
            _statusStore);
        _pasteOrchestrator = new ClipboardPasteOrchestrator(
            _appConfigStore,
            new RedisConnectionOptionsFactory(_secretStore),
            new RedisClipReadClient());
        _clipboardTextWriter = new WinFormsClipboardTextWriter(_shellForm);
        _uploadSuppressionTracker = new ClipboardUploadSuppressionTracker(hashProvider, _clock);
        _historyHotkey = new GlobalHotkey(_shellForm);
        _historyHotkey.Pressed += (_, _) => OpenClipboardHistoryAtCursor();
        _historyHotkey.Register(AppConfigDefaults.HistoryHotkey);
        _clipboardMonitor.TextAvailable += OnClipboardTextAvailable;
        _statusMenuItem = new ToolStripMenuItem(
            TrayStatusFormatter.FormatMenuText(_statusStore.Current),
            null,
            (_, _) => ShowStatus());
        _openHistoryMenuItem = new ToolStripMenuItem(
            "Open clipboard history",
            null,
            (_, _) => OpenClipboardHistoryAtCursor());
        _configureHotkeyMenuItem = new ToolStripMenuItem(
            $"Configure hotkey... ({AppConfigDefaults.HistoryHotkey})",
            null,
            (_, _) => ShowHotkeyConfigurationDialog());
        _pauseResumeUploadsMenuItem = new ToolStripMenuItem(
            "Resume uploads",
            null,
            (_, _) => TogglePauseResumeUploads());

        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = BuildContextMenu(),
            Icon = SystemIcons.Application,
            Text = TrayStatusFormatter.FormatNotifyIconText(_statusStore.Current),
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowStatus();
        _statusStore.StatusChanged += OnStatusChanged;
        QueueConfigurationRefresh();
    }

    private async ValueTask<string> LoadHistoryHotkeyTextAsync(CancellationToken cancellationToken)
    {
        try
        {
            var config = await _appConfigStore
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
            return KeyboardHotkey.NormalizeOrDefault(config?.HistoryHotkey);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return AppConfigDefaults.HistoryHotkey;
        }
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusMenuItem);
        menu.Items.Add("Configure Redis...", null, (_, _) => ShowConfigurationDialog());
        menu.Items.Add(_openHistoryMenuItem);
        menu.Items.Add(_configureHotkeyMenuItem);
        menu.Items.Add(_pauseResumeUploadsMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        return menu;
    }

    private async void ShowStatus()
    {
        var statusText = await CreateStatusTextAsync().ConfigureAwait(true);
        MessageBox.Show(
            _shellForm,
            statusText,
            ApplicationMetadata.DisplayName,
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void ShowConfigurationDialog()
    {
        using var dialog = new RedisConfigurationDialog(
            new RedisConfigurationPresenter(_appConfigStore, _secretStore));
        if (dialog.ShowDialog(_shellForm) == DialogResult.OK)
        {
            QueueConfigurationRefresh();
        }
    }

    private void ShowHotkeyConfigurationDialog()
    {
        using var dialog = new HotkeyConfigurationDialog(_appConfigStore);
        if (dialog.ShowDialog(_shellForm) == DialogResult.OK)
        {
            QueueConfigurationRefresh();
        }
    }

    private async ValueTask<string> CreateStatusTextAsync()
    {
        await ValueTask.CompletedTask;
        return TrayStatusFormatter.FormatPopupText(_statusStore.Current);
    }

    private void OnStatusChanged(object? sender, SafeStatusUpdate update)
    {
        UpdateStatusSurfacesOnUiThread(update);
    }

    private void OnClipboardTextAvailable(object? sender, ClipboardTextChangedEventArgs e)
    {
        if (_uploadSuppressionTracker.ShouldSuppress(e.Candidate))
        {
            return;
        }

        if (!_clipboardUploadReady)
        {
            return;
        }

        _ = Task.Run(
            () => _uploadOrchestrator.UploadAsync(e.Candidate, _shutdownCancellation.Token),
            CancellationToken.None);
    }

    private async Task RefreshConfigurationStatusAsync()
    {
        try
        {
            var availability = await LoadUploadAvailabilityAsync(_shutdownCancellation.Token)
                .ConfigureAwait(false);

            ReportAndApplyAvailability(availability);
            var hotkeyText = await LoadHistoryHotkeyTextAsync(_shutdownCancellation.Token)
                .ConfigureAwait(false);
            RegisterHistoryHotkeyOnUiThread(hotkeyText);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            ReportSafeFailure();
        }
    }

    private async void OpenClipboardHistoryAtCursor()
    {
        if (_historyPickerForm is { IsDisposed: false })
        {
            _historyPickerForm.ShowAtCursor(_shellForm);
            return;
        }

        if (_historyLoadInProgress)
        {
            return;
        }

        _historyLoadInProgress = true;
        UpdateOpenHistoryMenuItem();
        var picker = new ClipboardHistoryPickerForm();
        _historyPickerForm = picker;
        picker.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_historyPickerForm, picker))
            {
                _historyPickerForm = null;
            }
        };
        picker.ItemSelected += HistoryPicker_ItemSelected;
        picker.ShowAtCursor(_shellForm);
        picker.ShowLoading();

        try
        {
            var readResult = await _pasteOrchestrator
                .ReadRecentAsync(AppConfigDefaults.HistoryPickerLimit, _shutdownCancellation.Token)
                .ConfigureAwait(true);

            if (!picker.IsDisposed)
            {
                picker.ShowResult(readResult);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!picker.IsDisposed)
            {
                picker.ShowResult(ClipboardHistoryReadResult.Failed(ClipboardPasteFailureReason.Unknown));
            }
        }
        finally
        {
            _historyLoadInProgress = false;
            UpdateOpenHistoryMenuItem();
        }
    }

    private async void HistoryPicker_ItemSelected(
        object? sender,
        ClipboardHistoryItemSelectedEventArgs e)
    {
        var picker = sender as ClipboardHistoryPickerForm;
        _uploadSuppressionTracker.SuppressText(e.Item.Text);
        try
        {
            var writeResult = await _clipboardTextWriter
                .TryWriteTextAsync(e.Item.Text, _shutdownCancellation.Token)
                .ConfigureAwait(true);
            if (!writeResult.Succeeded)
            {
                _uploadSuppressionTracker.Clear();
                picker?.ShowClipboardWriteFailure();
                return;
            }

            picker?.Close();
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            _uploadSuppressionTracker.Clear();
            picker?.ShowClipboardWriteFailure();
        }
    }

    private async Task<ClipboardUploadAvailability> LoadUploadAvailabilityAsync(
        CancellationToken cancellationToken)
    {
        AppConfig? config;
        try
        {
            config = await _appConfigStore
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return ClipboardUploadAvailability.Evaluate(config: null, hasRedisAccessKey: false);
        }

        var hasRedisAccessKey = await HasRedisAccessKeyAsync(config, cancellationToken)
            .ConfigureAwait(false);

        return ClipboardUploadAvailability.Evaluate(config, hasRedisAccessKey);
    }

    private async ValueTask<bool> HasRedisAccessKeyAsync(
        AppConfig? config,
        CancellationToken cancellationToken)
    {
        if (config is null || !config.Validate().IsValid)
        {
            return false;
        }

        try
        {
            var accessKey = await _secretStore
                .GetRedisAccessKeyAsync(cancellationToken)
                .ConfigureAwait(false);
            return !string.IsNullOrWhiteSpace(accessKey);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private async void TogglePauseResumeUploads()
    {
        _pauseResumeUploadsMenuItem.Enabled = false;
        try
        {
            if (_clipboardUploadReady)
            {
                await PauseUploadsAsync().ConfigureAwait(true);
            }
            else
            {
                await ResumeUploadsAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            if (!_shutdownCancellation.IsCancellationRequested)
            {
                _pauseResumeUploadsMenuItem.Enabled = true;
            }
        }
    }

    private async Task PauseUploadsAsync()
    {
        try
        {
            var config = await _appConfigStore
                .LoadAsync(_shutdownCancellation.Token)
                .ConfigureAwait(true);
            if (config is null)
            {
                ReportAndApplyAvailability(
                    ClipboardUploadAvailability.Evaluate(config: null, hasRedisAccessKey: false));
                return;
            }

            var pausedConfig = config with { UploadEnabled = false };
            await _appConfigStore
                .SaveAsync(pausedConfig, _shutdownCancellation.Token)
                .ConfigureAwait(true);

            var hasRedisAccessKey = await HasRedisAccessKeyAsync(
                    pausedConfig,
                    _shutdownCancellation.Token)
                .ConfigureAwait(true);
            ReportAndApplyAvailability(
                ClipboardUploadAvailability.Evaluate(pausedConfig, hasRedisAccessKey));
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            ReportSafeFailure();
        }
    }

    private async Task ResumeUploadsAsync()
    {
        AppConfig? config;
        try
        {
            config = await _appConfigStore
                .LoadAsync(_shutdownCancellation.Token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            ReportAndApplyAvailability(
                ClipboardUploadAvailability.Evaluate(config: null, hasRedisAccessKey: false));
            ShowConfigurationDialog();
            return;
        }

        if (config is null)
        {
            ReportAndApplyAvailability(
                ClipboardUploadAvailability.Evaluate(config: null, hasRedisAccessKey: false));
            ShowConfigurationDialog();
            return;
        }

        var enabledConfig = config with { UploadEnabled = true };
        if (!enabledConfig.Validate().IsValid)
        {
            ReportAndApplyAvailability(
                ClipboardUploadAvailability.Evaluate(enabledConfig, hasRedisAccessKey: false));
            ShowConfigurationDialog();
            return;
        }

        string? accessKey;
        try
        {
            accessKey = await _secretStore
                .GetRedisAccessKeyAsync(_shutdownCancellation.Token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            accessKey = null;
        }

        if (string.IsNullOrWhiteSpace(accessKey))
        {
            ReportAndApplyAvailability(
                ClipboardUploadAvailability.Evaluate(enabledConfig, hasRedisAccessKey: false));
            ShowConfigurationDialog();
            return;
        }

        try
        {
            await _appConfigStore
                .SaveAsync(enabledConfig, _shutdownCancellation.Token)
                .ConfigureAwait(true);
            ReportAndApplyAvailability(
                ClipboardUploadAvailability.Evaluate(enabledConfig, hasRedisAccessKey: true));
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            ReportSafeFailure();
        }
    }

    private void QueueConfigurationRefresh()
    {
        _ = Task.Run(RefreshConfigurationStatusAsync);
    }

    private void ReportAndApplyAvailability(ClipboardUploadAvailability availability)
    {
        _statusStore.Report(SafeStatusUpdate.ForState(
            availability.StatusState,
            _clock.UtcNow,
            redisEndpoint: availability.RedisEndpoint));
        ApplyAvailabilityOnUiThread(availability);
    }

    private void ReportSafeFailure()
    {
        _statusStore.Report(SafeStatusUpdate.ForState(
            AppStatusState.UploadFailed,
            _clock.UtcNow,
            failureReason: ClipboardUploadFailureReason.Unknown));
        ApplyAvailabilityOnUiThread(
            ClipboardUploadAvailability.Evaluate(config: null, hasRedisAccessKey: false));
    }

    private void ApplyAvailabilityOnUiThread(ClipboardUploadAvailability availability)
    {
        if (_shellForm.IsDisposed)
        {
            return;
        }

        if (_shellForm.InvokeRequired)
        {
            try
            {
                _shellForm.BeginInvoke((Action)(() => ApplyAvailability(availability)));
            }
            catch (InvalidOperationException)
            {
            }

            return;
        }

        ApplyAvailability(availability);
    }

    private void UpdateStatusSurfacesOnUiThread(SafeStatusUpdate update)
    {
        if (_shellForm.IsDisposed)
        {
            return;
        }

        if (_shellForm.InvokeRequired)
        {
            try
            {
                _shellForm.BeginInvoke((Action)(() => UpdateStatusSurfaces(update)));
            }
            catch (InvalidOperationException)
            {
            }

            return;
        }

        UpdateStatusSurfaces(update);
    }

    private void UpdateStatusSurfaces(SafeStatusUpdate update)
    {
        _statusMenuItem.Text = TrayStatusFormatter.FormatMenuText(update);
        _notifyIcon.Text = TrayStatusFormatter.FormatNotifyIconText(update);
    }

    private void ApplyAvailability(ClipboardUploadAvailability availability)
    {
        _clipboardUploadReady = availability.CanUpload;
        _redisReadReady = availability.CanReadFromRedis;

        if (availability.ShouldMonitorClipboard)
        {
            try
            {
                if (!_clipboardMonitor.IsRunning)
                {
                    _clipboardMonitor.Start();
                }
            }
            catch
            {
                _clipboardUploadReady = false;
                _statusStore.Report(SafeStatusUpdate.ForState(
                    AppStatusState.UploadFailed,
                    _clock.UtcNow,
                    failureReason: ClipboardUploadFailureReason.Unknown,
                    redisEndpoint: availability.RedisEndpoint));
            }
        }
        else if (_clipboardMonitor.IsRunning)
        {
            _clipboardMonitor.Stop();
        }

        _pauseResumeUploadsMenuItem.Text = _clipboardUploadReady
            ? "Pause uploads"
            : "Resume uploads";
        UpdateOpenHistoryMenuItem();
    }

    private void UpdateOpenHistoryMenuItem()
    {
        _openHistoryMenuItem.Enabled = !_historyLoadInProgress
            && !_shutdownCancellation.IsCancellationRequested;
        _openHistoryMenuItem.Text = _historyLoadInProgress
            ? "Opening clipboard history..."
            : "Open clipboard history";
    }

    private void RegisterHistoryHotkeyOnUiThread(string hotkeyText)
    {
        if (_shellForm.IsDisposed)
        {
            return;
        }

        if (_shellForm.InvokeRequired)
        {
            try
            {
                _shellForm.BeginInvoke((Action)(() => RegisterHistoryHotkey(hotkeyText)));
            }
            catch (InvalidOperationException)
            {
            }

            return;
        }

        RegisterHistoryHotkey(hotkeyText);
    }

    private void RegisterHistoryHotkey(string hotkeyText)
    {
        _historyHotkey.Register(hotkeyText);
        var registeredHotkey = string.IsNullOrWhiteSpace(_historyHotkey.RegisteredHotkeyText)
            ? "not registered"
            : _historyHotkey.RegisteredHotkeyText;
        _configureHotkeyMenuItem.Text = $"Configure hotkey... ({registeredHotkey})";
    }

    protected override void ExitThreadCore()
    {
        _shutdownCancellation.Cancel();
        _statusStore.Report(SafeStatusUpdate.ForState(AppStatusState.Exiting, _clock.UtcNow));
        _statusStore.StatusChanged -= OnStatusChanged;
        _clipboardMonitor.TextAvailable -= OnClipboardTextAvailable;
        _historyHotkey.Dispose();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _clipboardMonitor.Dispose();
        (_uploadOrchestrator as IDisposable)?.Dispose();
        _shutdownCancellation.Dispose();
        _shellForm.Dispose();
        base.ExitThreadCore();
    }
}
