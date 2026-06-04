using UniversalClipboard.Clipboard;

namespace UniversalClipboard.Uploads;

public interface IClipboardUploadOrchestrator
{
    Task<ClipboardUploadResult> UploadAsync(
        ClipboardTextCandidate candidate,
        CancellationToken cancellationToken = default);
}
