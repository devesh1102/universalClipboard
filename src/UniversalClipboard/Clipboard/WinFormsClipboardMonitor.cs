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

    public event EventHandler<ClipboardImageChangedEventArgs>? ImageAvailable;

    public bool ImageCaptureEnabled { get; set; }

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

        if (!ImageCaptureEnabled || !TryReadImage())
        {
            var result = _textReader.TryReadText(observedUtc.Value);
            if (result.Candidate is { } candidate)
            {
                TextAvailable?.Invoke(this, new ClipboardTextChangedEventArgs(candidate));
            }
        }

        ClipboardUpdateProcessed?.Invoke(this, EventArgs.Empty);
    }

    private bool TryReadImage()
    {
        for (var attempt = 0; attempt < WinFormsClipboardTextReader.DefaultMaxAttempts; attempt++)
        {
            try
            {
                return TryReadImageOnce();
            }
            catch (ExternalException) when (attempt < WinFormsClipboardTextReader.DefaultMaxAttempts - 1)
            {
                Thread.Sleep(WinFormsClipboardTextReader.DefaultRetryDelay);
            }
            catch (ExternalException)
            {
                return false;
            }
            catch (ThreadStateException)
            {
                return false;
            }
        }

        return false;
    }

    private bool TryReadImageOnce()
    {
        try
        {
            var sequence = ClipboardNativeMethods.GetClipboardSequenceNumber();
            if (System.Windows.Forms.Clipboard.ContainsFileDropList())
            {
                var files = System.Windows.Forms.Clipboard.GetFileDropList().Cast<string>().ToArray();
                if (files.Length is > 0 and <= 10 && files.All(static path =>
                    Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(path).Equals(".jpeg", StringComparison.OrdinalIgnoreCase)))
                {
                    if (ClipboardNativeMethods.GetClipboardSequenceNumber() != sequence)
                    {
                        return false;
                    }
                    ImageAvailable?.Invoke(this, new ClipboardImageChangedEventArgs(
                        null, files, sequence));
                    return true;
                }

                return false;
            }

            var data = System.Windows.Forms.Clipboard.GetDataObject();
            if (data?.GetDataPresent("PNG") == true)
            {
                var encoded = data.GetData("PNG");
                using var stream = encoded switch
                {
                    Stream sourceStream when sourceStream.CanSeek && sourceStream.Length <= 50 * 1024 * 1024 => sourceStream,
                    byte[] bytes when bytes.Length <= 50 * 1024 * 1024 => new MemoryStream(bytes, writable: false),
                    _ => null
                };
                if (stream is not null)
                {
                    stream.Position = 0;
                    using var png = Image.FromStream(stream);
                    return PublishImage(png, sequence);
                }
            }

            if (System.Windows.Forms.Clipboard.ContainsImage())
            {
                using var source = System.Windows.Forms.Clipboard.GetImage();
                return source is not null && PublishImage(source, sequence);
            }
        }
        catch (ArgumentException)
        {
        }
        catch (OutOfMemoryException)
        {
        }

        return false;
    }

    private bool PublishImage(Image source, uint sequence)
    {
        if (source.Width <= 0 || source.Height <= 0 || (long)source.Width * source.Height > 32_000_000)
        {
            return false;
        }

        var image = new Bitmap(source);
        if (ImageAvailable is null || ClipboardNativeMethods.GetClipboardSequenceNumber() != sequence)
        {
            image.Dispose();
            return false;
        }

        ImageAvailable.Invoke(this, new ClipboardImageChangedEventArgs(
            image, [], sequence));
        return true;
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
