namespace UniversalClipboard.Clipboard;

public interface IClipboardMonitor : IDisposable
{
    event EventHandler? ClipboardUpdated;

    event EventHandler? ClipboardUpdateProcessed;

    event EventHandler<ClipboardTextChangedEventArgs>? TextAvailable;

    bool IsRunning { get; }

    void Start();

    void Stop();
}

public sealed class ClipboardTextChangedEventArgs : EventArgs
{
    public ClipboardTextChangedEventArgs(ClipboardTextCandidate candidate)
    {
        Candidate = candidate ?? throw new ArgumentNullException(nameof(candidate));
    }

    public ClipboardTextCandidate Candidate { get; }
}
