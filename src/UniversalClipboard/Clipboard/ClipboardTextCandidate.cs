using System.Text;

namespace UniversalClipboard.Clipboard;

public sealed record ClipboardTextCandidate
{
    public ClipboardTextCandidate(string text, DateTimeOffset observedUtc)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        ObservedUtc = observedUtc;
    }

    public string Text { get; }

    public DateTimeOffset ObservedUtc { get; }

    public int Utf8ByteLength => Encoding.UTF8.GetByteCount(Text);
}
