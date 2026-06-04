namespace UniversalClipboard.Uploads;

public interface IClipboardUploadDeduplicationTracker
{
    bool IsDuplicateHash(string sha256Hex);

    void RecordSuccessfulUploadHash(string sha256Hex);

    void RecordUploadResult(string sha256Hex, ClipboardUploadResult result);
}
