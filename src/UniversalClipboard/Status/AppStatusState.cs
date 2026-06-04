namespace UniversalClipboard.Status;

public enum AppStatusState
{
    NotConfigured,
    Paused,
    Connecting,
    Ready,
    Uploading,
    UploadSucceeded,
    UploadSkipped,
    UploadFailed,
    Exiting
}
