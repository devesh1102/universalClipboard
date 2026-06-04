using UniversalClipboard.Clipboard;
using UniversalClipboard.Configuration;
using UniversalClipboard.Uploads;
using Xunit;

namespace UniversalClipboard.Tests.Uploads;

public sealed class ClipboardUploadPolicyTests
{
    private static readonly DateTimeOffset ObservedUtc = DateTimeOffset.UnixEpoch;

    [Fact]
    public void EvaluateSkipsEmptyText()
    {
        var decision = Evaluate(string.Empty);

        AssertSkipped(decision, ClipboardUploadSkipReason.EmptyText, expectedBytes: 0);
    }

    [Fact]
    public void EvaluateSkipsWhitespaceText()
    {
        const string whitespace = " \r\n\t";

        var decision = Evaluate(whitespace);

        AssertSkipped(decision, ClipboardUploadSkipReason.EmptyText, expectedBytes: 4);
    }

    [Fact]
    public void EvaluateAllowsExactlyMaxUtf8Bytes()
    {
        var text = new string('a', AppConfigDefaults.MaxTextBytes);

        var decision = Evaluate(text);

        Assert.True(decision.ShouldUpload);
        Assert.False(decision.ShouldSkip);
        Assert.Equal(AppConfigDefaults.MaxTextBytes, decision.TextByteLength);
        Assert.Null(decision.SkipReason);
    }

    [Fact]
    public void EvaluateCountsEmojiAsUtf8BytesNotCharacters()
    {
        var text = string.Concat(Enumerable.Repeat("😀", AppConfigDefaults.MaxTextBytes / 4));

        var decision = Evaluate(text);

        Assert.True(decision.ShouldUpload);
        Assert.Equal(AppConfigDefaults.MaxTextBytes, decision.TextByteLength);
        Assert.Equal(AppConfigDefaults.MaxTextBytes / 2, text.Length);
    }

    [Fact]
    public void EvaluateAllowsMultilineWithoutNormalizing()
    {
        const string text = "first line\r\nsecond line\nthird line";

        var decision = Evaluate(text);

        Assert.True(decision.ShouldUpload);
        Assert.Equal(34, decision.TextByteLength);
        Assert.Equal(text, new ClipboardTextCandidate(text, ObservedUtc).Text);
    }

    [Fact]
    public void EvaluateSkipsTextLargerThanMaxUtf8Bytes()
    {
        var text = new string('a', AppConfigDefaults.MaxTextBytes + 1);

        var decision = Evaluate(text);

        AssertSkipped(
            decision,
            ClipboardUploadSkipReason.TooLarge,
            AppConfigDefaults.MaxTextBytes + 1);
    }

    [Fact]
    public void EvaluateSkipsEmojiTextLargerThanMaxUtf8Bytes()
    {
        var text = string.Concat(Enumerable.Repeat("😀", (AppConfigDefaults.MaxTextBytes / 4) + 1));

        var decision = Evaluate(text);

        AssertSkipped(
            decision,
            ClipboardUploadSkipReason.TooLarge,
            AppConfigDefaults.MaxTextBytes + 4);
    }

    [Fact]
    public void EvaluateSkipsDuplicateWithSafeResultShape()
    {
        var decision = Evaluate("abc", isDuplicate: true);

        AssertSkipped(decision, ClipboardUploadSkipReason.Duplicate, expectedBytes: 3);

        var result = decision.ToSkippedUploadResult();
        Assert.Equal(ClipboardUploadDisposition.Skipped, result.Disposition);
        Assert.Null(result.ClipId);
        Assert.Equal(3, result.TextByteLength);
        Assert.Equal(ClipboardUploadSkipReason.Duplicate, result.SkipReason);
        Assert.Null(result.FailureReason);
    }

    private static ClipboardUploadPolicyDecision Evaluate(string text, bool isDuplicate = false) =>
        ClipboardUploadPolicy.Evaluate(new ClipboardTextCandidate(text, ObservedUtc), isDuplicate);

    private static void AssertSkipped(
        ClipboardUploadPolicyDecision decision,
        ClipboardUploadSkipReason expectedReason,
        int expectedBytes)
    {
        Assert.False(decision.ShouldUpload);
        Assert.True(decision.ShouldSkip);
        Assert.Equal(expectedBytes, decision.TextByteLength);
        Assert.Equal(expectedReason, decision.SkipReason);
    }
}
