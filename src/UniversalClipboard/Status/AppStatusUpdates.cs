namespace UniversalClipboard.Status;

public interface IAppStatusUpdateSink
{
    void Report(SafeStatusUpdate update);
}

public interface IAppStatusSnapshot
{
    SafeStatusUpdate Current { get; }
}

public sealed class InMemoryAppStatusStore : IAppStatusUpdateSink, IAppStatusSnapshot
{
    private readonly object _syncRoot = new();
    private SafeStatusUpdate _current;

    public InMemoryAppStatusStore()
        : this(SafeStatusUpdate.ForState(AppStatusState.NotConfigured, DateTimeOffset.UtcNow))
    {
    }

    public InMemoryAppStatusStore(SafeStatusUpdate initialUpdate)
    {
        _current = initialUpdate ?? throw new ArgumentNullException(nameof(initialUpdate));
    }

    public SafeStatusUpdate Current
    {
        get
        {
            lock (_syncRoot)
            {
                return _current;
            }
        }
    }

    public event EventHandler<SafeStatusUpdate>? StatusChanged;

    public void Report(SafeStatusUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);

        lock (_syncRoot)
        {
            _current = update;
        }

        StatusChanged?.Invoke(this, update);
    }
}
