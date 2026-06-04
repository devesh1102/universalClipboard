namespace UniversalClipboard.Clipboard;

internal sealed class ClipboardUpdateDebouncer
{
    private DateTimeOffset? _latestObservedUtc;

    public ClipboardUpdateDebouncer(TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Debounce interval must be positive.");
        }

        if (interval.TotalMilliseconds > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Debounce interval is too large for a WinForms timer.");
        }

        Interval = interval;
    }

    public TimeSpan Interval { get; }

    public int IntervalMilliseconds => Math.Max(1, (int)Math.Ceiling(Interval.TotalMilliseconds));

    public bool HasPending => _latestObservedUtc is not null;

    public void RecordUpdate(DateTimeOffset observedUtc)
    {
        _latestObservedUtc = observedUtc;
    }

    public DateTimeOffset? ConsumePending()
    {
        var observedUtc = _latestObservedUtc;
        _latestObservedUtc = null;
        return observedUtc;
    }

    public void Clear()
    {
        _latestObservedUtc = null;
    }
}
