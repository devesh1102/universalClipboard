using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

using FormsClipboard = System.Windows.Forms.Clipboard;

namespace UniversalClipboard.Clipboard;

public sealed class WinFormsClipboardTextReader : IClipboardTextReader
{
    internal const int DefaultMaxAttempts = 3;
    internal static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(20);

    private readonly IClipboardTextSource _textSource;
    private readonly int _maxAttempts;
    private readonly TimeSpan _retryDelay;
    private readonly IClipboardRetryDelay _retryDelayStrategy;

    public WinFormsClipboardTextReader()
        : this(
            new WinFormsClipboardTextSource(),
            DefaultMaxAttempts,
            DefaultRetryDelay,
            new ThreadSleepClipboardRetryDelay())
    {
    }

    internal WinFormsClipboardTextReader(
        IClipboardTextSource textSource,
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

        _textSource = textSource ?? throw new ArgumentNullException(nameof(textSource));
        _maxAttempts = maxAttempts;
        _retryDelay = retryDelay;
        _retryDelayStrategy = retryDelayStrategy ?? throw new ArgumentNullException(nameof(retryDelayStrategy));
    }

    public ClipboardReadResult TryReadText(DateTimeOffset observedUtc)
    {
        for (var attempt = 1; attempt <= _maxAttempts; attempt++)
        {
            try
            {
                return TryReadTextOnce(observedUtc);
            }
            catch (ExternalException) when (attempt < _maxAttempts)
            {
                _retryDelayStrategy.Wait(_retryDelay);
            }
            catch (ExternalException)
            {
                return ClipboardReadResult.Skipped(ClipboardReadSkipReason.ClipboardUnavailable);
            }
            catch (ThreadStateException)
            {
                return ClipboardReadResult.Skipped(ClipboardReadSkipReason.ClipboardUnavailable);
            }
        }

        return ClipboardReadResult.Skipped(ClipboardReadSkipReason.ClipboardUnavailable);
    }

    private ClipboardReadResult TryReadTextOnce(DateTimeOffset observedUtc)
    {
        if (!_textSource.ContainsUnicodeText())
        {
            return ClipboardReadResult.Skipped(ClipboardReadSkipReason.NoTextFormat);
        }

        var text = _textSource.GetUnicodeText();
        if (string.IsNullOrWhiteSpace(text))
        {
            return ClipboardReadResult.Skipped(ClipboardReadSkipReason.EmptyText);
        }

        return ClipboardReadResult.FromText(new ClipboardTextCandidate(text, observedUtc));
    }
}

internal interface IClipboardTextSource
{
    bool ContainsUnicodeText();

    string GetUnicodeText();
}

internal sealed class WinFormsClipboardTextSource : IClipboardTextSource
{
    public bool ContainsUnicodeText() => FormsClipboard.ContainsText(TextDataFormat.UnicodeText);

    public string GetUnicodeText() => FormsClipboard.GetText(TextDataFormat.UnicodeText);
}

internal interface IClipboardRetryDelay
{
    void Wait(TimeSpan delay);
}

internal sealed class ThreadSleepClipboardRetryDelay : IClipboardRetryDelay
{
    public void Wait(TimeSpan delay)
    {
        if (delay > TimeSpan.Zero)
        {
            Thread.Sleep(delay);
        }
    }
}
