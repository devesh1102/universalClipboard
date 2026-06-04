using UniversalClipboard.Clipboard;
using Xunit;

namespace UniversalClipboard.Tests.Clipboard;

public sealed class ClipboardTextReadPolicyTests
{
    private static readonly DateTimeOffset ObservedUtc = DateTimeOffset.UnixEpoch;

    [Fact]
    public void FromPlainTextFormatSkipsImageFileAndHtmlOnlyClipboardData()
    {
        var result = ClipboardTextReadPolicy.FromPlainTextFormat(
            hasPlainTextFormat: false,
            text: null,
            ObservedUtc);

        Assert.False(result.HasText);
        Assert.Null(result.Candidate);
        Assert.Equal(ClipboardReadSkipReason.NoTextFormat, result.SkipReason);
    }

    [Fact]
    public void FromPlainTextFormatSkipsEmptyText()
    {
        var result = ClipboardTextReadPolicy.FromPlainTextFormat(
            hasPlainTextFormat: true,
            text: string.Empty,
            ObservedUtc);

        Assert.False(result.HasText);
        Assert.Equal(ClipboardReadSkipReason.EmptyText, result.SkipReason);
    }

    [Fact]
    public void FromPlainTextFormatSkipsWhitespaceText()
    {
        var result = ClipboardTextReadPolicy.FromPlainTextFormat(
            hasPlainTextFormat: true,
            text: " \r\n\t",
            ObservedUtc);

        Assert.False(result.HasText);
        Assert.Equal(ClipboardReadSkipReason.EmptyText, result.SkipReason);
    }

    [Fact]
    public void FromPlainTextFormatReturnsPlainTextCandidateAndIgnoresOtherFormats()
    {
        var result = ClipboardTextReadPolicy.FromPlainTextFormat(
            hasPlainTextFormat: true,
            text: "plain text",
            ObservedUtc);

        Assert.True(result.HasText);
        Assert.Null(result.SkipReason);
        Assert.NotNull(result.Candidate);
        Assert.Equal("plain text", result.Candidate.Text);
        Assert.Equal(ObservedUtc, result.Candidate.ObservedUtc);
    }
}
