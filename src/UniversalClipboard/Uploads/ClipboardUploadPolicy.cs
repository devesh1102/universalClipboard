using UniversalClipboard.Clipboard;
using UniversalClipboard.Configuration;

namespace UniversalClipboard.Uploads;

public static class ClipboardUploadPolicy
{
    public static ClipboardUploadPolicyDecision Evaluate(
        ClipboardTextCandidate candidate,
        bool isDuplicate = false,
        int maxTextBytes = AppConfigDefaults.MaxTextBytes)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (maxTextBytes is <= 0 or > AppConfigDefaults.MaxTextBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxTextBytes),
                $"Max text bytes must be between 1 and {AppConfigDefaults.MaxTextBytes}.");
        }

        var textByteLength = candidate.Utf8ByteLength;

        if (string.IsNullOrWhiteSpace(candidate.Text))
        {
            return ClipboardUploadPolicyDecision.Skipped(
                ClipboardUploadSkipReason.EmptyText,
                textByteLength);
        }

        if (textByteLength > maxTextBytes)
        {
            return ClipboardUploadPolicyDecision.Skipped(
                ClipboardUploadSkipReason.TooLarge,
                textByteLength);
        }

        if (isDuplicate)
        {
            return ClipboardUploadPolicyDecision.Skipped(
                ClipboardUploadSkipReason.Duplicate,
                textByteLength);
        }

        return ClipboardUploadPolicyDecision.Uploadable(textByteLength);
    }
}
