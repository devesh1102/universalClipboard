using System;
using System.Drawing;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;
using UniversalClipboard.Clipboard;
using UniversalClipboard.Configuration;
using UniversalClipboard.Diagnostics;
using UniversalClipboard.Hashing;
using UniversalClipboard.Hotkeys;
using UniversalClipboard.Images;
using UniversalClipboard.Pasting;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using UniversalClipboard.Status;
using UniversalClipboard.SystemServices;
using UniversalClipboard.Uploads;

namespace UniversalClipboard;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private static readonly int[] SystemClipboardSyncIntervalPresetsSeconds =
        [5, 10, 15, 30, 60];

    private readonly ClipboardShellForm _shellForm;
    private readonly IClipboardMonitor _clipboardMonitor;
    private readonly IAppConfigStore _appConfigStore;
    private readonly ISecretStore _secretStore;
    private readonly IClock _clock;
    private readonly InMemoryAppStatusStore _statusStore;
    private readonly IClipboardUploadOrchestrator _uploadOrchestrator;
    private readonly IClipboardPasteOrchestrator _pasteOrchestrator;
    private readonly ClipboardHistoryCache _historyCache;
    private readonly IClipboardTextWriter _clipboardTextWriter;
    private readonly ImageSyncSettingsStore _imageSettingsStore;
    private readonly ISecretStore _imageSecretStore;
    private readonly ImageClipService _imageClipService;
    private readonly ImageFileCache _imageFileCache = new();
    private uint _ownImageClipboardSequence;
    private uint _configurationClipboardSequence;
    private bool _configurationDialogOpen;
    private readonly ClipboardUploadSuppressionTracker _uploadSuppressionTracker;
    private readonly IClipHashProvider _hashProvider;
    private readonly GlobalHotkey _historyHotkey;
    private readonly IForegroundPasteTarget _foregroundPasteTarget;
    private readonly IStartupRegistration _startupRegistration;
    private readonly CancellationTokenSource _shutdownCancellation = new();
    private readonly System.Windows.Forms.Timer _systemClipboardSyncTimer;
    private readonly object _systemClipboardSyncGate = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _writeStatusMenuItem;
    private readonly ToolStripMenuItem _historyStatusMenuItem;
    private readonly ToolStripMenuItem _openHistoryMenuItem;
    private readonly ToolStripMenuItem _refreshHistoryMenuItem;
    private readonly ToolStripMenuItem _systemClipboardSyncMenuItem;
    private readonly ToolStripMenuItem _systemClipboardSyncIntervalMenuItem;
    private readonly ToolStripMenuItem[] _systemClipboardSyncIntervalOptionMenuItems;
    private readonly ToolStripMenuItem _configureHotkeyMenuItem;
    private readonly ToolStripMenuItem _pauseResumeUploadsMenuItem;
    private readonly ToolStripMenuItem _startWithWindowsMenuItem;
    private ClipboardHistoryPickerForm? _historyPickerForm;
    private ForegroundWindowTarget _historyPasteTarget = ForegroundWindowTarget.None;
    private ClipboardHistoryReadResult? _lastHistoryRefreshResult;
    private string _registeredHistoryHotkeyText = AppConfigDefaults.HistoryHotkey;
    private bool _clipboardUploadReady;
    private bool _redisReadReady;
    private bool _historyLoadInProgress;
    private bool _systemClipboardSyncPreferenceEnabled;
    private bool _systemClipboardSyncActive;
    private int _systemClipboardSyncIntervalSeconds =
        AppConfigDefaults.SystemClipboardSyncIntervalSeconds;
    private string? _lastSystemClipboardSyncHash;
    private string? _lastUserClipboardHash;
    private DateTimeOffset _lastUserClipboardObservedUtc;
    private int _historyRefreshInProgress;
    private long _clipboardUpdateGeneration;
    private long _settledClipboardUpdateGeneration;

    public TrayApplicationContext()
    {
        _shellForm = new ClipboardShellForm();
        _ = _shellForm.Handle;
        _clipboardMonitor = new WinFormsClipboardMonitor(_shellForm, new WinFormsClipboardTextReader());
        _appConfigStore = new JsonAppConfigStore();
        _secretStore = new WindowsSecretStore();
        _imageSettingsStore = new ImageSyncSettingsStore();
        _imageSecretStore = ImageSyncSettingsStore.CreateSecretStore();
        _imageClipService = new ImageClipService(
            _imageSettingsStore, _imageSecretStore, _appConfigStore,
            new RedisConnectionOptionsFactory(_secretStore));
        _ = Task.Run(() => _imageFileCache.DeleteExpired(DateTimeOffset.UtcNow));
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
        _historyCache = new ClipboardHistoryCache();
        _clipboardTextWriter = new WinFormsClipboardTextWriter(_shellForm);
        _uploadSuppressionTracker = new ClipboardUploadSuppressionTracker(hashProvider, _clock);
        _hashProvider = hashProvider;
        _historyHotkey = new GlobalHotkey(_shellForm);
        _foregroundPasteTarget = new WindowsForegroundPasteTarget();
        _startupRegistration = CreateStartupRegistration();
        _systemClipboardSyncTimer = new System.Windows.Forms.Timer
        {
            Interval = AppConfigDefaults.SystemClipboardSyncIntervalSeconds * 1000
        };
        _systemClipboardSyncTimer.Tick += (_, _) => QueueHistoryCacheRefresh();
        _historyHotkey.Pressed += (_, _) => OpenClipboardHistoryAtCursor();
        _historyHotkey.Register(AppConfigDefaults.HistoryHotkey);
        _clipboardMonitor.ClipboardUpdated += OnClipboardUpdated;
        _clipboardMonitor.ClipboardUpdateProcessed += OnClipboardUpdateProcessed;
        _clipboardMonitor.TextAvailable += OnClipboardTextAvailable;
        _clipboardMonitor.ImageAvailable += OnClipboardImageAvailable;
        _writeStatusMenuItem = new ToolStripMenuItem(
            FormatWriteStatusMenuText(_statusStore.Current));
        _historyStatusMenuItem = new ToolStripMenuItem(
            FormatHistoryStatusMenuText());
        _openHistoryMenuItem = new ToolStripMenuItem(
            FormatOpenHistoryMenuText(),
            null,
            (_, _) => OpenClipboardHistoryAtCursor());
        _refreshHistoryMenuItem = new ToolStripMenuItem(
            "Refresh history",
            null,
            (_, _) => QueueHistoryCacheRefresh());
        _systemClipboardSyncMenuItem = new ToolStripMenuItem(
            "Sync to Windows clipboard: Off",
            null,
            (_, _) => ToggleSystemClipboardSync());
        _systemClipboardSyncIntervalMenuItem = new ToolStripMenuItem("Clipboard sync interval");
        _systemClipboardSyncIntervalOptionMenuItems = SystemClipboardSyncIntervalPresetsSeconds
            .Select(CreateSystemClipboardSyncIntervalOptionMenuItem)
            .ToArray();
        _systemClipboardSyncIntervalMenuItem.DropDownItems.AddRange(
            _systemClipboardSyncIntervalOptionMenuItems);
        _configureHotkeyMenuItem = new ToolStripMenuItem(
            "Configure hotkey...",
            null,
            (_, _) => ShowHotkeyConfigurationDialog());
        _pauseResumeUploadsMenuItem = new ToolStripMenuItem(
            "Resume uploads",
            null,
            (_, _) => TogglePauseResumeUploads());
        _startWithWindowsMenuItem = new ToolStripMenuItem(
            "Start with Windows",
            null,
            (_, _) => ToggleStartWithWindows());

        _notifyIcon = new NotifyIcon
        {
            ContextMenuStrip = BuildContextMenu(),
            Icon = SystemIcons.Application,
            Text = TrayStatusFormatter.FormatNotifyIconText(_statusStore.Current),
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowStatus();
        _statusStore.StatusChanged += OnStatusChanged;
        RefreshStartWithWindowsMenuItem();
        QueueConfigurationRefresh();
    }

    private static IStartupRegistration CreateStartupRegistration()
    {
        var executablePath = ResolveStartupExecutablePath();
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            return new WindowsStartupRegistration(ApplicationMetadata.DisplayName, executablePath);
        }

        const string reason = "The current UniversalClipboard executable path could not be determined.";
        ApplicationLog.WriteWarning($"Start-with-Windows registration unavailable: {reason}");
        return new UnavailableStartupRegistration(reason);
    }

    private static string? ResolveStartupExecutablePath()
    {
        if (IsRunnableWindowsExecutable(Application.ExecutablePath))
        {
            return Application.ExecutablePath;
        }

        if (IsRunnableWindowsExecutable(Environment.ProcessPath))
        {
            return Environment.ProcessPath;
        }

        return null;
    }

    private static bool IsRunnableWindowsExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)
            || !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !string.Equals(Path.GetFileName(path), "dotnet.exe", StringComparison.OrdinalIgnoreCase);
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
        menu.Items.Add(_writeStatusMenuItem);
        menu.Items.Add(_historyStatusMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_openHistoryMenuItem);
        menu.Items.Add(_refreshHistoryMenuItem);
        menu.Items.Add(_systemClipboardSyncMenuItem);
        menu.Items.Add(_systemClipboardSyncIntervalMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_pauseResumeUploadsMenuItem);
        menu.Items.Add(_startWithWindowsMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Configure Redis...", null, (_, _) => ShowConfigurationDialog());
        menu.Items.Add("Configure image sync...", null, (_, _) => ShowImageConfigurationDialog());
        menu.Items.Add(_configureHotkeyMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        return menu;
    }

    private ToolStripMenuItem CreateSystemClipboardSyncIntervalOptionMenuItem(int seconds)
    {
        var menuItem = new ToolStripMenuItem(
            FormatSystemClipboardSyncIntervalOptionText(seconds),
            null,
            (_, _) => SetSystemClipboardSyncInterval(seconds))
        {
            Tag = seconds
        };
        return menuItem;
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
        _configurationDialogOpen = true;
        try
        {
            using var dialog = new RedisConfigurationDialog(
                new RedisConfigurationPresenter(_appConfigStore, _secretStore));
            if (dialog.ShowDialog(_shellForm) == DialogResult.OK)
            {
                QueueConfigurationRefresh();
            }
        }
        finally
        {
            _configurationClipboardSequence = ClipboardNativeMethods.GetClipboardSequenceNumber();
            _configurationDialogOpen = false;
        }
    }

    private async void ShowImageConfigurationDialog()
    {
        _configurationDialogOpen = true;
        DialogResult result;
        try
        {
            using var dialog = new ImageSyncConfigurationDialog(_imageSettingsStore, _imageSecretStore);
            result = dialog.ShowDialog(_shellForm);
        }
        finally
        {
            _configurationClipboardSequence = ClipboardNativeMethods.GetClipboardSequenceNumber();
            _configurationDialogOpen = false;
        }

        if (result == DialogResult.OK)
        {
            await RefreshImageCaptureSettingAsync();
            QueueHistoryCacheRefresh();
        }
    }

    private async Task RefreshImageCaptureSettingAsync()
    {
        try
        {
            var enabled = await _imageClipService.IsEnabledAsync(_shutdownCancellation.Token);
            if (!_shellForm.IsDisposed)
            {
                if (_shellForm.InvokeRequired)
                {
                    _shellForm.BeginInvoke((Action)(() => _clipboardMonitor.ImageCaptureEnabled = enabled));
                }
                else
                {
                    _clipboardMonitor.ImageCaptureEnabled = enabled;
                }
            }
        }
        catch
        {
            _clipboardMonitor.ImageCaptureEnabled = false;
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

    private void ToggleStartWithWindows()
    {
        var enable = !_startWithWindowsMenuItem.Checked;
        try
        {
            if (enable)
            {
                _startupRegistration.Enable();
            }
            else
            {
                _startupRegistration.Disable();
            }

            RefreshStartWithWindowsMenuItem();
        }
        catch (UnauthorizedAccessException)
        {
            ShowStartupRegistrationFailure(enable);
        }
        catch (SecurityException)
        {
            ShowStartupRegistrationFailure(enable);
        }
        catch (IOException)
        {
            ShowStartupRegistrationFailure(enable);
        }
    }

    private void RefreshStartWithWindowsMenuItem()
    {
        try
        {
            _startWithWindowsMenuItem.Enabled = true;
            _startWithWindowsMenuItem.Checked = _startupRegistration.IsEnabled();
            _startWithWindowsMenuItem.Text = _startWithWindowsMenuItem.Checked
                ? "Start with Windows: On"
                : "Start with Windows: Off";
        }
        catch (UnauthorizedAccessException)
        {
            DisableStartWithWindowsMenuItem();
        }
        catch (SecurityException)
        {
            DisableStartWithWindowsMenuItem();
        }
        catch (IOException)
        {
            DisableStartWithWindowsMenuItem();
        }
    }

    private void DisableStartWithWindowsMenuItem()
    {
        _startWithWindowsMenuItem.Enabled = false;
        _startWithWindowsMenuItem.Checked = false;
        _startWithWindowsMenuItem.Text = "Start with Windows: unavailable";
    }

    private void ShowStartupRegistrationFailure(bool enable)
    {
        MessageBox.Show(
            _shellForm,
            enable
                ? "UniversalClipboard could not be added to Windows startup. Check Windows permissions and try again."
                : "UniversalClipboard could not be removed from Windows startup. Check Windows permissions and try again.",
            ApplicationMetadata.DisplayName,
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        RefreshStartWithWindowsMenuItem();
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

    private void OnClipboardUpdated(object? sender, EventArgs e)
    {
        System.Threading.Interlocked.Increment(ref _clipboardUpdateGeneration);
        if (_clipboardMonitor.ImageCaptureEnabled
            && ClipboardNativeMethods.GetClipboardSequenceNumber() != _ownImageClipboardSequence)
        {
            lock (_systemClipboardSyncGate)
            {
                _lastUserClipboardObservedUtc = _clock.UtcNow;
            }
        }
    }

    private void OnClipboardUpdateProcessed(object? sender, EventArgs e)
    {
        System.Threading.Interlocked.Exchange(
            ref _settledClipboardUpdateGeneration,
            CurrentClipboardUpdateGeneration());
    }

    private void OnClipboardTextAvailable(object? sender, ClipboardTextChangedEventArgs e)
    {
        if (_configurationDialogOpen
            || ClipboardNativeMethods.GetClipboardSequenceNumber() == _configurationClipboardSequence)
        {
            return;
        }

        var shouldSuppressUpload = _uploadSuppressionTracker.ShouldSuppress(e.Candidate);
        if (!shouldSuppressUpload)
        {
            RecordUserClipboardObservation(e.Candidate);
        }

        if (shouldSuppressUpload)
        {
            return;
        }

        if (!_clipboardUploadReady)
        {
            return;
        }

        _ = Task.Run(
            () => UploadClipboardTextAsync(e.Candidate),
            CancellationToken.None);
    }

    private void OnClipboardImageAvailable(object? sender, ClipboardImageChangedEventArgs e)
    {
        if (_configurationDialogOpen || e.SequenceNumber == _ownImageClipboardSequence
            || e.SequenceNumber == _configurationClipboardSequence)
        {
            e.Image?.Dispose();
            return;
        }

        lock (_systemClipboardSyncGate)
        {
            _lastUserClipboardHash = null;
            _lastUserClipboardObservedUtc = _clock.UtcNow;
        }

        if (!_clipboardUploadReady)
        {
            e.Image?.Dispose();
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var settings = await _imageSettingsStore.LoadAsync(_shutdownCancellation.Token);
                if (e.Image is not null)
                {
                    using (e.Image)
                    using (var stream = new MemoryStream())
                    {
                        e.Image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                        await _imageClipService.UploadAsync(
                            stream.ToArray(), "screenshot.png", "image/png", false, _shutdownCancellation.Token);
                    }
                }
                else
                {
                    foreach (var path in e.FilePaths)
                    {
                        var name = Path.GetFileName(path);
                        var type = Path.GetExtension(name).Equals(".png", StringComparison.OrdinalIgnoreCase)
                            ? "image/png" : "image/jpeg";
                        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
                        if (file.Length <= 0 || file.Length > settings.MaxImageBytes)
                        {
                            throw new InvalidDataException("Image file exceeds the configured limit.");
                        }

                        using var data = new MemoryStream((int)file.Length);
                        var buffer = new byte[81920];
                        int count;
                        while ((count = await file.ReadAsync(buffer, _shutdownCancellation.Token)) != 0)
                        {
                            if (data.Length + count > settings.MaxImageBytes)
                            {
                                throw new InvalidDataException("Image file exceeds the configured limit.");
                            }
                            await data.WriteAsync(buffer.AsMemory(0, count), _shutdownCancellation.Token);
                        }

                        await _imageClipService.UploadAsync(
                            data.ToArray(), name, type, true, _shutdownCancellation.Token);
                    }
                }

                QueueHistoryCacheRefresh();
            }
            catch (OperationCanceledException)
            {
                e.Image?.Dispose();
            }
            catch
            {
                e.Image?.Dispose();
                if (!_shellForm.IsDisposed)
                {
                    _shellForm.BeginInvoke((Action)(() =>
                        _notifyIcon.ShowBalloonTip(3000, "Image sync", "Image upload failed. Check image sync settings.", ToolTipIcon.Warning)));
                }
            }
        });
    }

    private async Task RefreshConfigurationStatusAsync()
    {
        try
        {
            var availability = await LoadUploadAvailabilityAsync(_shutdownCancellation.Token)
                .ConfigureAwait(false);

            ReportAndApplyAvailability(availability);
            await RefreshImageCaptureSettingAsync().ConfigureAwait(false);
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
            _historyPickerForm.ActivatePicker();
            return;
        }

        if (_historyLoadInProgress)
        {
            return;
        }

        _historyLoadInProgress = true;
        UpdateOpenHistoryMenuItem();
        var clipboardUpdateGenerationAtRefreshStart = CurrentClipboardUpdateGeneration();
        _historyPasteTarget = _foregroundPasteTarget.CaptureCurrent();
        var picker = new ClipboardHistoryPickerForm(_imageClipService);
        _historyPickerForm = picker;
        picker.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_historyPickerForm, picker))
            {
                _historyPickerForm = null;
                _historyPasteTarget = ForegroundWindowTarget.None;
            }
        };
        picker.ItemSelected += HistoryPicker_ItemSelected;
        picker.ImageSyncConfigurationRequested += (_, _) =>
        {
            picker.Close();
            ShowImageConfigurationDialog();
        };
        picker.ShowAtCursor(_shellForm, _historyPasteTarget.PreferredPickerLocation);
        var cachedResult = _historyCache.Snapshot();
        if (cachedResult is { HasItems: true })
        {
            picker.ShowCachedResult(cachedResult);
        }
        else
        {
            picker.ShowLoading();
        }

        try
        {
            var readResult = await ReadAndCacheHistoryAsync(
                    clipboardUpdateGenerationAtRefreshStart,
                    _shutdownCancellation.Token)
                .ConfigureAwait(true);

            if (!picker.IsDisposed)
            {
                if (readResult.Disposition == ClipboardPasteReadDisposition.Failed
                    && cachedResult is { HasItems: true })
                {
                    picker.ShowCachedRefreshFailure();
                }
                else
                {
                    picker.ShowResult(readResult);
                }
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

    private async Task UploadClipboardTextAsync(Clipboard.ClipboardTextCandidate candidate)
    {
        var uploadResult = await _uploadOrchestrator
            .UploadAsync(candidate, _shutdownCancellation.Token)
            .ConfigureAwait(false);

        if (uploadResult.Disposition == Uploads.ClipboardUploadDisposition.Uploaded
            && _redisReadReady)
        {
            QueueHistoryCacheRefresh();
        }
    }

    private void RecordUserClipboardObservation(Clipboard.ClipboardTextCandidate candidate)
    {
        var hash = _hashProvider.ComputeSha256Hex(candidate.Text);
        lock (_systemClipboardSyncGate)
        {
            _lastUserClipboardHash = hash;
            _lastUserClipboardObservedUtc = candidate.ObservedUtc;
        }
    }

    private async void HistoryPicker_ItemSelected(
        object? sender,
        ClipboardHistoryItemSelectedEventArgs e)
    {
        var picker = sender as ClipboardHistoryPickerForm;
        var pasteTarget = _historyPasteTarget;
        if (e.Item.Image is { } image)
        {
            await PasteImageAsync(picker, pasteTarget, image, e.Action);
            return;
        }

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

            RecordSystemClipboardSyncWrite(e.Item.Text);
            RecordUserClipboardObservation(new ClipboardTextCandidate(e.Item.Text, _clock.UtcNow));
            picker?.Close();
            var pasted = await _foregroundPasteTarget
                .PasteAsync(pasteTarget, _shutdownCancellation.Token)
                .ConfigureAwait(true);
            if (!pasted)
            {
                ShowAutomaticPasteFailure();
            }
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

    private async Task PasteImageAsync(
        ClipboardHistoryPickerForm? picker,
        ForegroundWindowTarget pasteTarget,
        ImageClip image,
        ClipboardHistoryAction action)
    {
        var expectedGeneration = CurrentClipboardUpdateGeneration();
        var expectedSequence = ClipboardNativeMethods.GetClipboardSequenceNumber();
        try
        {
            var bytes = await _imageClipService.DownloadAsync(image, _shutdownCancellation.Token);
            if (action == ClipboardHistoryAction.SaveAs)
            {
                picker?.Close();
                using var dialog = new SaveFileDialog
                {
                    FileName = image.FileName,
                    Filter = image.ContentType == "image/png"
                        ? "PNG image (*.png)|*.png" : "JPEG image (*.jpg;*.jpeg)|*.jpg;*.jpeg",
                    OverwritePrompt = true
                };
                if (dialog.ShowDialog(_shellForm) == DialogResult.OK)
                {
                    var temporaryPath = Path.Combine(
                        Path.GetDirectoryName(dialog.FileName)!,
                        $".universalclipboard-{Guid.NewGuid():N}.tmp");
                    try
                    {
                        await File.WriteAllBytesAsync(temporaryPath, bytes, _shutdownCancellation.Token);
                        File.Move(temporaryPath, dialog.FileName, overwrite: true);
                    }
                    finally
                    {
                        if (File.Exists(temporaryPath))
                        {
                            File.Delete(temporaryPath);
                        }
                    }
                }
                return;
            }

            var selectedAction = action == ClipboardHistoryAction.Default
                ? (image.IsFile ? ClipboardHistoryAction.PasteFile : ClipboardHistoryAction.PasteImage)
                : action;
            string? path = null;
            if (selectedAction is ClipboardHistoryAction.PasteFile or ClipboardHistoryAction.PastePath)
            {
                path = await _imageFileCache.StoreAsync(image, bytes, _shutdownCancellation.Token);
            }

            bool ClipboardUnchanged() =>
                CurrentClipboardUpdateGeneration() == expectedGeneration
                && ClipboardNativeMethods.GetClipboardSequenceNumber() == expectedSequence;
            if (!ClipboardUnchanged())
            {
                picker?.ShowClipboardChanged();
                return;
            }

            if (selectedAction == ClipboardHistoryAction.PastePath)
            {
                _uploadSuppressionTracker.SuppressText(path!);
                var result = await _clipboardTextWriter.TryWriteTextAsync(
                    path!, ClipboardUnchanged,
                    _shutdownCancellation.Token);
                if (!result.Succeeded)
                {
                    _uploadSuppressionTracker.Clear();
                    if (result.WasSkipped)
                    {
                        picker?.ShowClipboardChanged();
                    }
                    else
                    {
                        picker?.ShowClipboardWriteFailure();
                    }
                    return;
                }
            }
            else if (selectedAction == ClipboardHistoryAction.PasteFile)
            {
                var paths = new System.Collections.Specialized.StringCollection { path! };
                var data = new DataObject();
                data.SetFileDropList(paths);
                using var effect = new MemoryStream(BitConverter.GetBytes(1));
                data.SetData("Preferred DropEffect", effect);
                if (!await WriteImageClipboardAsync(
                    () => System.Windows.Forms.Clipboard.SetDataObject(data, true), ClipboardUnchanged))
                {
                    picker?.ShowClipboardWriteFailure();
                    return;
                }
                _ownImageClipboardSequence = ClipboardNativeMethods.GetClipboardSequenceNumber();
            }
            else
            {
                using var stream = new MemoryStream(bytes, writable: false);
                using var source = Image.FromStream(stream);
                using var bitmap = new Bitmap(source);
                var data = new DataObject();
                data.SetImage(bitmap);
                using var png = image.ContentType == "image/png" ? new MemoryStream(bytes, writable: false) : null;
                if (png is not null)
                {
                    data.SetData("PNG", false, png);
                }
                if (!await WriteImageClipboardAsync(
                    () => System.Windows.Forms.Clipboard.SetDataObject(data, true), ClipboardUnchanged))
                {
                    picker?.ShowClipboardWriteFailure();
                    return;
                }
                _ownImageClipboardSequence = ClipboardNativeMethods.GetClipboardSequenceNumber();
            }

            lock (_systemClipboardSyncGate)
            {
                _lastUserClipboardHash = null;
                _lastUserClipboardObservedUtc = _clock.UtcNow;
            }

            picker?.Close();
            if (!await _foregroundPasteTarget.PasteAsync(pasteTarget, _shutdownCancellation.Token))
            {
                ShowAutomaticPasteFailure();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (picker is { IsDisposed: false })
            {
                picker.ShowClipboardWriteFailure();
            }
            else
            {
                MessageBox.Show(_shellForm, "The image could not be downloaded or saved.",
                    ApplicationMetadata.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private async Task<bool> WriteImageClipboardAsync(Action write, Func<bool> shouldWrite)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            _shutdownCancellation.Token.ThrowIfCancellationRequested();
            if (!shouldWrite())
            {
                return false;
            }

            try
            {
                write();
                return true;
            }
            catch (System.Runtime.InteropServices.ExternalException) when (attempt < 2)
            {
                await Task.Delay(20, _shutdownCancellation.Token);
            }
        }

        return false;
    }

    private void ShowAutomaticPasteFailure()
    {
        MessageBox.Show(
            _shellForm,
            "The selected item was copied to the clipboard, but automatic paste could not focus the previous window. Press Ctrl+V to paste it.",
            ApplicationMetadata.DisplayName,
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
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

    private async void ToggleSystemClipboardSync()
    {
        var enable = !_systemClipboardSyncPreferenceEnabled;
        _systemClipboardSyncMenuItem.Enabled = false;
        try
        {
            await SystemClipboardSyncPreference
                .SetEnabledAsync(_appConfigStore, enable, _shutdownCancellation.Token)
                .ConfigureAwait(true);
            _systemClipboardSyncPreferenceEnabled = enable;
            UpdateSystemClipboardSyncMenuItem();
            QueueConfigurationRefresh();
            if (enable)
            {
                ShowClipboardHistoryDisabledWarningIfNeeded();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (AppConfigValidationException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        catch (InvalidDataException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        catch (UnauthorizedAccessException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        catch (IOException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        finally
        {
            if (!_shutdownCancellation.IsCancellationRequested)
            {
                _systemClipboardSyncMenuItem.Enabled = true;
            }
        }
    }

    private async void SetSystemClipboardSyncInterval(int seconds)
    {
        if (seconds == _systemClipboardSyncIntervalSeconds)
        {
            return;
        }

        _systemClipboardSyncIntervalMenuItem.Enabled = false;
        try
        {
            var config = await _appConfigStore
                .LoadAsync(_shutdownCancellation.Token)
                .ConfigureAwait(true)
                ?? new AppConfig();
            var updatedConfig = config with { SystemClipboardSyncIntervalSeconds = seconds };
            await _appConfigStore
                .SaveAsync(updatedConfig, _shutdownCancellation.Token)
                .ConfigureAwait(true);
            _systemClipboardSyncIntervalSeconds = seconds;
            UpdateSystemClipboardSyncIntervalMenuItem();
            UpdateSystemClipboardSyncTimer();
            if (_systemClipboardSyncActive)
            {
                QueueHistoryCacheRefresh();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (AppConfigValidationException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        catch (InvalidDataException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        catch (UnauthorizedAccessException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        catch (IOException)
        {
            ShowSystemClipboardSyncPreferenceFailure();
        }
        finally
        {
            if (!_shutdownCancellation.IsCancellationRequested)
            {
                _systemClipboardSyncIntervalMenuItem.Enabled = true;
            }
        }
    }

    private void QueueConfigurationRefresh()
    {
        _ = Task.Run(RefreshConfigurationStatusAsync);
    }

    private void ReportAndApplyAvailability(ClipboardUploadAvailability availability)
    {
        _historyCache.Clear();
        _lastHistoryRefreshResult = null;
        _statusStore.Report(SafeStatusUpdate.ForState(
            availability.StatusState,
            _clock.UtcNow,
            redisEndpoint: availability.RedisEndpoint));
        ApplyAvailabilityOnUiThread(availability);
        if (availability.CanReadFromRedis)
        {
            QueueHistoryCacheRefresh();
        }
    }

    private void QueueHistoryCacheRefresh()
    {
        if (!_redisReadReady
            || _shutdownCancellation.IsCancellationRequested)
        {
            UpdateHistoryStatusOnUiThread();
            return;
        }

        if (Interlocked.CompareExchange(ref _historyRefreshInProgress, 1, 0) != 0)
        {
            return;
        }

        UpdateHistoryStatusOnUiThread();
        var clipboardUpdateGenerationAtRefreshStart = CurrentClipboardUpdateGeneration();
        _ = Task.Run(
            async () =>
            {
                try
                {
                    await ReadAndCacheHistoryAsync(
                            clipboardUpdateGenerationAtRefreshStart,
                            _shutdownCancellation.Token)
                        .ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Exchange(ref _historyRefreshInProgress, 0);
                    UpdateHistoryStatusOnUiThread();
                }
            },
            CancellationToken.None);
    }

    private async Task<ClipboardHistoryReadResult> ReadAndCacheHistoryAsync(
        long clipboardUpdateGenerationAtRefreshStart,
        CancellationToken cancellationToken)
    {
        var readResult = await _pasteOrchestrator
            .ReadRecentAsync(AppConfigDefaults.HistoryPickerLimit, cancellationToken)
            .ConfigureAwait(false);
        await TrySyncSystemClipboardAsync(
                readResult,
                clipboardUpdateGenerationAtRefreshStart,
                cancellationToken)
            .ConfigureAwait(false);
        try
        {
            var images = await _imageClipService.ReadRecentAsync(cancellationToken).ConfigureAwait(false);
            if (images.Count > 0)
            {
                var items = readResult.Items.Concat(images.Select(ClipboardHistoryItem.FromImage))
                    .OrderByDescending(static item => item.CreatedUtc)
                    .Take(AppConfigDefaults.HistoryPickerLimit)
                    .ToArray();
                readResult = ClipboardHistoryReadResult.Found(items, readResult.RedisEndpoint ?? string.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            readResult = readResult.WithImageSyncUnavailable();
        }

        _historyCache.ApplyRefreshResult(readResult);
        _lastHistoryRefreshResult = readResult;
        UpdateHistoryStatusOnUiThread();
        return readResult;
    }

    private async Task TrySyncSystemClipboardAsync(
        ClipboardHistoryReadResult readResult,
        long clipboardUpdateGenerationAtRefreshStart,
        CancellationToken cancellationToken)
    {
        if (!readResult.HasItems)
        {
            return;
        }

        var item = readResult.Items[0];
        var itemHash = _hashProvider.ComputeSha256Hex(item.Text);
        var expectedClipboardUpdateGeneration = clipboardUpdateGenerationAtRefreshStart;
        if (ShouldSkipSystemClipboardSync(itemHash, item.CreatedUtc))
        {
            return;
        }

        _uploadSuppressionTracker.SuppressText(item.Text);
        var writeResult = await _clipboardTextWriter
            .TryWriteTextAsync(
                item.Text,
                () => CurrentClipboardUpdateGeneration() == expectedClipboardUpdateGeneration
                    && !ShouldSkipSystemClipboardSync(itemHash, item.CreatedUtc),
                cancellationToken)
            .ConfigureAwait(false);
        if (writeResult.WasSkipped)
        {
            return;
        }

        if (!writeResult.Succeeded)
        {
            _uploadSuppressionTracker.Clear();
            return;
        }

        RecordSystemClipboardSyncWrite(item.Text);
    }

    private long CurrentClipboardUpdateGeneration()
        => System.Threading.Interlocked.Read(ref _clipboardUpdateGeneration);

    private bool ShouldSkipSystemClipboardSync(string itemHash, DateTimeOffset itemCreatedUtc)
    {
        if (HasPendingClipboardUpdate())
        {
            return true;
        }

        lock (_systemClipboardSyncGate)
        {
            return !_systemClipboardSyncActive
                || _configurationDialogOpen
                || string.Equals(itemHash, _lastSystemClipboardSyncHash, StringComparison.Ordinal)
                || string.Equals(itemHash, _lastUserClipboardHash, StringComparison.Ordinal)
                || (_lastUserClipboardObservedUtc != default
                    && _lastUserClipboardObservedUtc > itemCreatedUtc);
        }
    }

    private bool HasPendingClipboardUpdate()
        => CurrentClipboardUpdateGeneration()
            != System.Threading.Interlocked.Read(ref _settledClipboardUpdateGeneration);

    private void RecordSystemClipboardSyncWrite(string text)
    {
        var hash = _hashProvider.ComputeSha256Hex(text);
        lock (_systemClipboardSyncGate)
        {
            _lastSystemClipboardSyncHash = hash;
        }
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
        _writeStatusMenuItem.Text = FormatWriteStatusMenuText(update);
        _notifyIcon.Text = TrayStatusFormatter.FormatNotifyIconText(update);
        _notifyIcon.Icon = SelectTrayIcon(update.State);
    }

    private void ApplyAvailability(ClipboardUploadAvailability availability)
    {
        _clipboardUploadReady = availability.CanUpload;
        _redisReadReady = availability.CanReadFromRedis;
        _systemClipboardSyncPreferenceEnabled = availability.SystemClipboardSyncEnabled;
        _systemClipboardSyncActive = availability.CanSyncSystemClipboard;
        _systemClipboardSyncIntervalSeconds = availability.SystemClipboardSyncIntervalSeconds;
        _systemClipboardSyncTimer.Interval = _systemClipboardSyncIntervalSeconds * 1000;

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
        UpdateSystemClipboardSyncMenuItem();
        UpdateSystemClipboardSyncIntervalMenuItem();
        UpdateSystemClipboardSyncTimer();
        UpdateOpenHistoryMenuItem();
        UpdateHistoryStatusMenuItems();
    }

    private void UpdateOpenHistoryMenuItem()
    {
        _openHistoryMenuItem.Enabled = !_historyLoadInProgress
            && !_shutdownCancellation.IsCancellationRequested;
        _openHistoryMenuItem.Text = _historyLoadInProgress
            ? "Opening clipboard history..."
            : FormatOpenHistoryMenuText();
        _refreshHistoryMenuItem.Enabled = _redisReadReady
            && !IsHistoryRefreshInProgress
            && !_shutdownCancellation.IsCancellationRequested;
    }

    private void UpdateHistoryStatusOnUiThread()
    {
        if (_shellForm.IsDisposed)
        {
            return;
        }

        if (_shellForm.InvokeRequired)
        {
            try
            {
                _shellForm.BeginInvoke((Action)UpdateHistoryStatusMenuItems);
            }
            catch (InvalidOperationException)
            {
            }

            return;
        }

        UpdateHistoryStatusMenuItems();
    }

    private void UpdateHistoryStatusMenuItems()
    {
        _historyStatusMenuItem.Text = FormatHistoryStatusMenuText();
        UpdateOpenHistoryMenuItem();
    }

    private bool IsHistoryRefreshInProgress => Volatile.Read(ref _historyRefreshInProgress) != 0;

    private string FormatOpenHistoryMenuText()
        => string.IsNullOrWhiteSpace(_registeredHistoryHotkeyText)
            || string.Equals(_registeredHistoryHotkeyText, "not registered", StringComparison.Ordinal)
                ? "Open clipboard history"
                : $"Open clipboard history\t{_registeredHistoryHotkeyText}";

    private static string FormatWriteStatusMenuText(SafeStatusUpdate status)
    {
        var prefix = status.State switch
        {
            AppStatusState.Ready or AppStatusState.UploadSucceeded => "OK",
            AppStatusState.Paused or AppStatusState.UploadSkipped => "PAUSED",
            AppStatusState.NotConfigured => "SETUP",
            AppStatusState.UploadFailed => "ERROR",
            AppStatusState.Connecting or AppStatusState.Uploading => "BUSY",
            AppStatusState.Exiting => "EXIT",
            _ => "INFO"
        };

        return $"Write: {prefix} - {status.State}";
    }

    private string FormatHistoryStatusMenuText()
    {
        var snapshot = _historyCache.Snapshot();
        if (IsHistoryRefreshInProgress)
        {
            return snapshot is { HasItems: true }
                ? $"History: refreshing ({snapshot.Items.Count} cached)"
                : "History: refreshing";
        }

        if (!_redisReadReady)
        {
            return "History: Redis read not ready";
        }

        if (snapshot is { HasItems: true })
        {
            return $"History: {snapshot.Items.Count} cached";
        }

        return _lastHistoryRefreshResult switch
        {
            { Disposition: ClipboardPasteReadDisposition.Skipped, SkipReason: ClipboardPasteSkipReason.NoClip } =>
                "History: no Redis items",
            { Disposition: ClipboardPasteReadDisposition.Failed, FailureReason: ClipboardPasteFailureReason.RedisUnavailable } =>
                "History: Redis unavailable",
            { Disposition: ClipboardPasteReadDisposition.Failed } =>
                "History: refresh failed",
            _ => "History: ready"
        };
    }

    private void UpdateSystemClipboardSyncMenuItem()
    {
        _systemClipboardSyncMenuItem.Checked = _systemClipboardSyncPreferenceEnabled;
        _systemClipboardSyncMenuItem.Text = _systemClipboardSyncPreferenceEnabled
            ? _redisReadReady
                ? "Sync to Windows clipboard: On"
                : "Sync to Windows clipboard: On (waiting for Redis)"
            : "Sync to Windows clipboard: Off";
    }

    private void UpdateSystemClipboardSyncIntervalMenuItem()
    {
        _systemClipboardSyncIntervalMenuItem.Text =
            $"Clipboard sync interval: {FormatSystemClipboardSyncIntervalOptionText(_systemClipboardSyncIntervalSeconds)}";
        foreach (var item in _systemClipboardSyncIntervalOptionMenuItems)
        {
            item.Checked = item.Tag is int seconds
                && seconds == _systemClipboardSyncIntervalSeconds;
        }
    }

    private static string FormatSystemClipboardSyncIntervalOptionText(int seconds)
        => seconds == 60
            ? "1 minute"
            : $"{seconds} seconds";

    private void UpdateSystemClipboardSyncTimer()
    {
        if (_systemClipboardSyncActive && !_shutdownCancellation.IsCancellationRequested)
        {
            if (!_systemClipboardSyncTimer.Enabled)
            {
                _systemClipboardSyncTimer.Start();
            }

            return;
        }

        _systemClipboardSyncTimer.Stop();
    }

    private void ShowSystemClipboardSyncPreferenceFailure()
    {
        MessageBox.Show(
            _shellForm,
            "UniversalClipboard could not update the Windows clipboard sync setting. Check app configuration permissions and try again.",
            ApplicationMetadata.DisplayName,
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
        QueueConfigurationRefresh();
    }

    private void ShowClipboardHistoryDisabledWarningIfNeeded()
    {
        if (IsWindowsClipboardHistoryEnabled())
        {
            return;
        }

        MessageBox.Show(
            _shellForm,
            "Sync to Windows clipboard is enabled, but Windows Clipboard History appears to be off. Turn on Settings > System > Clipboard > Clipboard history if Win+V does not show synced clips.",
            ApplicationMetadata.DisplayName,
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private static bool IsWindowsClipboardHistoryEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Clipboard");
        return key?.GetValue("EnableClipboardHistory") is int value && value != 0;
    }

    private static Icon SelectTrayIcon(AppStatusState state)
    {
        return state switch
        {
            AppStatusState.Ready or AppStatusState.UploadSucceeded => SystemIcons.Information,
            AppStatusState.NotConfigured or AppStatusState.Paused or AppStatusState.UploadSkipped => SystemIcons.Warning,
            AppStatusState.UploadFailed => SystemIcons.Error,
            _ => SystemIcons.Application
        };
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
        _registeredHistoryHotkeyText = registeredHotkey;
        _configureHotkeyMenuItem.Text = "Configure hotkey...";
        UpdateOpenHistoryMenuItem();
    }

    protected override void ExitThreadCore()
    {
        _shutdownCancellation.Cancel();
        _statusStore.Report(SafeStatusUpdate.ForState(AppStatusState.Exiting, _clock.UtcNow));
        _statusStore.StatusChanged -= OnStatusChanged;
        _systemClipboardSyncTimer.Stop();
        _systemClipboardSyncTimer.Dispose();
        _clipboardMonitor.ClipboardUpdated -= OnClipboardUpdated;
        _clipboardMonitor.ClipboardUpdateProcessed -= OnClipboardUpdateProcessed;
        _clipboardMonitor.TextAvailable -= OnClipboardTextAvailable;
        _clipboardMonitor.ImageAvailable -= OnClipboardImageAvailable;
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
