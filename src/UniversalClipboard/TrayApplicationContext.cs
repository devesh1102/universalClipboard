using System;
using System.Drawing;
using System.Windows.Forms;
using UniversalClipboard.Clipboard;
using UniversalClipboard.Configuration;
using UniversalClipboard.Hashing;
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
    private readonly CancellationTokenSource _shutdownCancellation = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusMenuItem;
    private readonly ToolStripMenuItem _pauseResumeUploadsMenuItem;
    private bool _clipboardUploadReady;

    public TrayApplicationContext()
    {
        _shellForm = new ClipboardShellForm();
        _ = _shellForm.Handle;
        _clipboardMonitor = new WinFormsClipboardMonitor(_shellForm, new WinFormsClipboardTextReader());
        _appConfigStore = new JsonAppConfigStore();
        _secretStore = new WindowsSecretStore();
        _clock = new SystemClock();
        _statusStore = new InMemoryAppStatusStore(
            SafeStatusUpdate.ForState(AppStatusState.NotConfigured, _clock.UtcNow));
        _uploadOrchestrator = new ClipboardUploadOrchestrator(
            _appConfigStore,
            new RedisConnectionOptionsFactory(_secretStore),
            new RedisClipUploadClient(),
            new InMemoryClipboardUploadDeduplicationTracker(),
            new Sha256ClipHashProvider(),
            new TimestampClipIdGenerator(),
            _clock,
            _statusStore);
        _clipboardMonitor.TextAvailable += OnClipboardTextAvailable;
        _statusMenuItem = new ToolStripMenuItem(
            TrayStatusFormatter.FormatMenuText(_statusStore.Current),
            null,
            (_, _) => ShowStatus());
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

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusMenuItem);
        menu.Items.Add("Configure Redis...", null, (_, _) => ShowConfigurationDialog());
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
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            ReportSafeFailure();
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

        var hasRedisAccessKey = false;
        if (config is not null && config.UploadEnabled && config.Validate().IsValid)
        {
            try
            {
                var accessKey = await _secretStore
                    .GetRedisAccessKeyAsync(cancellationToken)
                    .ConfigureAwait(false);
                hasRedisAccessKey = !string.IsNullOrWhiteSpace(accessKey);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                hasRedisAccessKey = false;
            }
        }

        return ClipboardUploadAvailability.Evaluate(config, hasRedisAccessKey);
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

            ReportAndApplyAvailability(
                ClipboardUploadAvailability.Evaluate(pausedConfig, hasRedisAccessKey: false));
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
    }

    protected override void ExitThreadCore()
    {
        _shutdownCancellation.Cancel();
        _statusStore.Report(SafeStatusUpdate.ForState(AppStatusState.Exiting, _clock.UtcNow));
        _statusStore.StatusChanged -= OnStatusChanged;
        _clipboardMonitor.TextAvailable -= OnClipboardTextAvailable;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _clipboardMonitor.Dispose();
        (_uploadOrchestrator as IDisposable)?.Dispose();
        _shutdownCancellation.Dispose();
        _shellForm.Dispose();
        base.ExitThreadCore();
    }
}
