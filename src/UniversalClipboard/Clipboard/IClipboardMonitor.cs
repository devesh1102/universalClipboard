namespace UniversalClipboard.Clipboard;

public interface IClipboardMonitor : IDisposable
{
    event EventHandler? ClipboardUpdated;

    event EventHandler? ClipboardUpdateProcessed;

    event EventHandler<ClipboardTextChangedEventArgs>? TextAvailable;

    event EventHandler<ClipboardImageChangedEventArgs>? ImageAvailable;

    bool ImageCaptureEnabled { get; set; }

    bool IsRunning { get; }

    void Start();

    void Stop();
}

public sealed class ClipboardImageChangedEventArgs : EventArgs
{
    public ClipboardImageChangedEventArgs(Image? image, IReadOnlyList<string> filePaths, uint sequenceNumber)
    {
        Image = image;
        FilePaths = filePaths;
        SequenceNumber = sequenceNumber;
    }

    public Image? Image { get; }

    public IReadOnlyList<string> FilePaths { get; }

    public uint SequenceNumber { get; }
}

public sealed class ClipboardTextChangedEventArgs : EventArgs
{
    public ClipboardTextChangedEventArgs(ClipboardTextCandidate candidate)
    {
        Candidate = candidate ?? throw new ArgumentNullException(nameof(candidate));
    }

    public ClipboardTextCandidate Candidate { get; }
}
