using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

using FormsClipboard = System.Windows.Forms.Clipboard;

namespace UniversalClipboard.Clipboard;

public sealed record ClipboardTextWriteResult(bool Succeeded, bool WasSkipped = false)
{
    public static ClipboardTextWriteResult Successful { get; } = new(true);

    public static ClipboardTextWriteResult Failed { get; } = new(false);

    public static ClipboardTextWriteResult Skipped { get; } = new(false, WasSkipped: true);
}

public interface IClipboardTextWriter
{
    Task<ClipboardTextWriteResult> TryWriteTextAsync(
        string text,
        CancellationToken cancellationToken = default);

    Task<ClipboardTextWriteResult> TryWriteTextAsync(
        string text,
        Func<bool> shouldWrite,
        CancellationToken cancellationToken = default);
}

public sealed class WinFormsClipboardTextWriter : IClipboardTextWriter
{
    internal const int DefaultMaxAttempts = 3;
    internal static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(20);

    private readonly IClipboardTextTarget _target;
    private readonly int _maxAttempts;
    private readonly TimeSpan _retryDelay;
    private readonly IClipboardRetryDelay _retryDelayStrategy;

    public WinFormsClipboardTextWriter(Control marshalControl)
        : this(
            new WinFormsClipboardTextTarget(marshalControl),
            DefaultMaxAttempts,
            DefaultRetryDelay,
            new ThreadSleepClipboardRetryDelay())
    {
    }

    internal WinFormsClipboardTextWriter(
        IClipboardTextTarget target,
        int maxAttempts,
        TimeSpan retryDelay,
        IClipboardRetryDelay retryDelayStrategy)
    {
        if (maxAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "Retry attempts must be positive.");
        }

        if (retryDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retryDelay), "Retry delay cannot be negative.");
        }

        _target = target ?? throw new ArgumentNullException(nameof(target));
        _maxAttempts = maxAttempts;
        _retryDelay = retryDelay;
        _retryDelayStrategy = retryDelayStrategy ?? throw new ArgumentNullException(nameof(retryDelayStrategy));
    }

    public Task<ClipboardTextWriteResult> TryWriteTextAsync(
        string text,
        CancellationToken cancellationToken = default)
        => TryWriteTextCoreAsync(text, shouldWrite: null, cancellationToken);

    public Task<ClipboardTextWriteResult> TryWriteTextAsync(
        string text,
        Func<bool> shouldWrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shouldWrite);
        return TryWriteTextCoreAsync(text, shouldWrite, cancellationToken);
    }

    private Task<ClipboardTextWriteResult> TryWriteTextCoreAsync(
        string text,
        Func<bool>? shouldWrite,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return Task.FromResult(_target.SetUnicodeText(text, shouldWrite));
            }
            catch (ExternalException) when (attempt < _maxAttempts)
            {
                _retryDelayStrategy.Wait(_retryDelay);
            }
            catch (ExternalException)
            {
                return Task.FromResult(ClipboardTextWriteResult.Failed);
            }
            catch (ThreadStateException)
            {
                return Task.FromResult(ClipboardTextWriteResult.Failed);
            }
            catch (InvalidOperationException)
            {
                return Task.FromResult(ClipboardTextWriteResult.Failed);
            }
        }

        return Task.FromResult(ClipboardTextWriteResult.Failed);
    }
}

internal interface IClipboardTextTarget
{
    ClipboardTextWriteResult SetUnicodeText(string text, Func<bool>? shouldWrite);
}

internal sealed class WinFormsClipboardTextTarget : IClipboardTextTarget
{
    private readonly Control _marshalControl;

    public WinFormsClipboardTextTarget(Control marshalControl)
    {
        _marshalControl = marshalControl ?? throw new ArgumentNullException(nameof(marshalControl));
    }

    public ClipboardTextWriteResult SetUnicodeText(string text, Func<bool>? shouldWrite)
    {
        if (_marshalControl.IsDisposed)
        {
            throw new InvalidOperationException("Clipboard owner window has been disposed.");
        }

        if (_marshalControl.InvokeRequired)
        {
            return (ClipboardTextWriteResult)_marshalControl.Invoke(
                (Func<ClipboardTextWriteResult>)(() => SetUnicodeTextCore(text, shouldWrite)));
        }

        return SetUnicodeTextCore(text, shouldWrite);
    }

    private static ClipboardTextWriteResult SetUnicodeTextCore(string text, Func<bool>? shouldWrite)
    {
        if (shouldWrite is not null && !shouldWrite())
        {
            return ClipboardTextWriteResult.Skipped;
        }

        FormsClipboard.SetText(text, TextDataFormat.UnicodeText);

        return ClipboardTextWriteResult.Successful;
    }
}
