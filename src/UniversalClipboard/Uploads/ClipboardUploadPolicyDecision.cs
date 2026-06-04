namespace UniversalClipboard.Uploads;

public sealed record ClipboardUploadPolicyDecision
{
    private ClipboardUploadPolicyDecision(
        bool shouldUpload,
        int textByteLength,
        ClipboardUploadSkipReason? skipReason)
    {
        if (textByteLength < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(textByteLength), "Text byte length cannot be negative.");
        }

        if (shouldUpload == skipReason.HasValue)
        {
            throw new ArgumentException("Upload decisions must either allow upload or provide a skip reason.");
        }

        ShouldUpload = shouldUpload;
        TextByteLength = textByteLength;
        SkipReason = skipReason;
    }

    public bool ShouldUpload { get; }

    public bool ShouldSkip => SkipReason is not null;

    public int TextByteLength { get; }

    public ClipboardUploadSkipReason? SkipReason { get; }

    public ClipboardUploadResult ToSkippedUploadResult()
    {
        if (SkipReason is null)
        {
            throw new InvalidOperationException("Uploadable decisions do not have a skip result.");
        }

        return ClipboardUploadResult.Skipped(SkipReason.Value, TextByteLength);
    }

    public static ClipboardUploadPolicyDecision Uploadable(int textByteLength) =>
        new(true, textByteLength, null);

    public static ClipboardUploadPolicyDecision Skipped(
        ClipboardUploadSkipReason reason,
        int textByteLength) =>
        new(false, textByteLength, reason);
}
