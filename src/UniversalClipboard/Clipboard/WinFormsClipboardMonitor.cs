using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace UniversalClipboard.Clipboard;

internal sealed class WinFormsClipboardMonitor : IClipboardMonitor
{
    internal static readonly TimeSpan DefaultDebounceInterval = TimeSpan.FromMilliseconds(200);

    private readonly ClipboardShellForm _shellForm;
    private readonly IClipboardTextReader _textReader;
    private readonly ClipboardUpdateDebouncer _debouncer;
    private readonly System.Windows.Forms.Timer _debounceTimer;
    private bool _isRegistered;
    private bool _isDisposed;

    public WinFormsClipboardMonitor(ClipboardShellForm shellForm, IClipboardTextReader textReader)
        : this(shellForm, textReader, DefaultDebounceInterval)
    {
    }

    internal WinFormsClipboardMonitor(
        ClipboardShellForm shellForm,
        IClipboardTextReader textReader,
        TimeSpan debounceInterval)
    {
        _shellForm = shellForm ?? throw new ArgumentNullException(nameof(shellForm));
        _textReader = textReader ?? throw new ArgumentNullException(nameof(textReader));
        _debouncer = new ClipboardUpdateDebouncer(debounceInterval);
        _debounceTimer = new System.Windows.Forms.Timer
        {
            Interval = _debouncer.IntervalMilliseconds
        };
        _debounceTimer.Tick += OnDebounceTimerTick;
    }

    public event EventHandler? ClipboardUpdated;

    public event EventHandler? ClipboardUpdateProcessed;

    public event EventHandler<ClipboardTextChangedEventArgs>? TextAvailable;

    public bool IsRunning => _isRegistered;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        EnsureOnUiThread();

        if (_isRegistered)
        {
            return;
        }

        _ = _shellForm.Handle;
        _shellForm.ClipboardUpdated += OnClipboardUpdated;

        if (!ClipboardNativeMethods.AddClipboardFormatListener(_shellForm.Handle))
        {
            _shellForm.ClipboardUpdated -= OnClipboardUpdated;
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Unable to register for clipboard update notifications.");
        }

        _isRegistered = true;
    }

    public void Stop()
    {
        if (_isDisposed && !_isRegistered)
        {
            return;
        }

        EnsureOnUiThread();
        _debounceTimer.Stop();
        _debouncer.Clear();

        if (!_isRegistered)
        {
            return;
        }

        _shellForm.ClipboardUpdated -= OnClipboardUpdated;

        if (_shellForm.IsHandleCreated)
        {
            _ = ClipboardNativeMethods.RemoveClipboardFormatListener(_shellForm.Handle);
        }

        _isRegistered = false;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        Stop();
        _debounceTimer.Tick -= OnDebounceTimerTick;
        _debounceTimer.Dispose();
        _isDisposed = true;
    }

    private void OnClipboardUpdated(object? sender, EventArgs e)
    {
        if (!_isRegistered || _isDisposed)
        {
            return;
        }

        _debouncer.RecordUpdate(DateTimeOffset.UtcNow);
        ClipboardUpdated?.Invoke(this, EventArgs.Empty);
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnDebounceTimerTick(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();

        if (!_isRegistered || _isDisposed)
        {
            _debouncer.Clear();
            return;
        }

        var observedUtc = _debouncer.ConsumePending();
        if (observedUtc is null)
        {
            return;
        }

        var result = _textReader.TryReadText(observedUtc.Value);
        if (result.Candidate is { } candidate)
        {
            TextAvailable?.Invoke(this, new ClipboardTextChangedEventArgs(candidate));
        }

        ClipboardUpdateProcessed?.Invoke(this, EventArgs.Empty);
    }

    private void EnsureOnUiThread()
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA ||
            (_shellForm.IsHandleCreated && _shellForm.InvokeRequired))
        {
            throw new InvalidOperationException("Clipboard monitor must be used on its WinForms STA UI thread.");
        }
    }
}
