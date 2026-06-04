namespace UniversalClipboard.Clipboard;

public interface IClipboardTextReader
{
    ClipboardReadResult TryReadText(DateTimeOffset observedUtc);
}
