using System.Runtime.InteropServices;
using UniversalClipboard.Clipboard;
using Xunit;

namespace UniversalClipboard.Tests.Clipboard;

public sealed class WinFormsClipboardTextReaderTests
{
    [Fact]
    public void TryReadTextReturnsTextCandidateWhenUnicodeTextExists()
    {
        var observedUtc = DateTimeOffset.UnixEpoch;
        var source = new FakeClipboardTextSource(containsText: true, text: "hello");
        var reader = CreateReader(source);

        var result = reader.TryReadText(observedUtc);

        Assert.True(result.HasText);
        Assert.Equal("hello", result.Candidate?.Text);
        Assert.Equal(observedUtc, result.Candidate?.ObservedUtc);
        Assert.Null(result.SkipReason);
    }

    [Fact]
    public void TryReadTextSkipsWhenClipboardHasNoUnicodeText()
    {
        var source = new FakeClipboardTextSource(containsText: false, text: "ignored");
        var reader = CreateReader(source);

        var result = reader.TryReadText(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasText);
        Assert.Equal(ClipboardReadSkipReason.NoTextFormat, result.SkipReason);
        Assert.Equal(1, source.ContainsTextCalls);
        Assert.Equal(0, source.GetTextCalls);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t")]
    public void TryReadTextSkipsEmptyOrWhitespaceOnlyText(string text)
    {
        var source = new FakeClipboardTextSource(containsText: true, text: text);
        var reader = CreateReader(source);

        var result = reader.TryReadText(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasText);
        Assert.Equal(ClipboardReadSkipReason.EmptyText, result.SkipReason);
    }

    [Fact]
    public void TryReadTextRetriesTransientClipboardLockFailure()
    {
        var source = new FakeClipboardTextSource(containsText: true, text: "after retry", failuresBeforeSuccess: 1);
        var delay = new CountingClipboardRetryDelay();
        var reader = CreateReader(source, delay);

        var result = reader.TryReadText(DateTimeOffset.UnixEpoch);

        Assert.True(result.HasText);
        Assert.Equal("after retry", result.Candidate?.Text);
        Assert.Equal(1, delay.WaitCalls);
        Assert.Equal(2, source.ContainsTextCalls);
    }

    [Fact]
    public void TryReadTextSkipsUnavailableAfterRetryAttemptsAreExhausted()
    {
        var source = new FakeClipboardTextSource(containsText: true, text: "never read", failuresBeforeSuccess: 10);
        var delay = new CountingClipboardRetryDelay();
        var reader = CreateReader(source, delay);

        var result = reader.TryReadText(DateTimeOffset.UnixEpoch);

        Assert.False(result.HasText);
        Assert.Equal(ClipboardReadSkipReason.ClipboardUnavailable, result.SkipReason);
        Assert.Equal(WinFormsClipboardTextReader.DefaultMaxAttempts - 1, delay.WaitCalls);
        Assert.Equal(WinFormsClipboardTextReader.DefaultMaxAttempts, source.ContainsTextCalls);
        Assert.Equal(0, source.GetTextCalls);
    }

    private static WinFormsClipboardTextReader CreateReader(
        FakeClipboardTextSource source,
        IClipboardRetryDelay? retryDelay = null)
    {
        return new WinFormsClipboardTextReader(
            source,
            WinFormsClipboardTextReader.DefaultMaxAttempts,
            TimeSpan.Zero,
            retryDelay ?? new CountingClipboardRetryDelay());
    }

    private sealed class FakeClipboardTextSource : IClipboardTextSource
    {
        private int _remainingFailures;

        public FakeClipboardTextSource(bool containsText, string text, int failuresBeforeSuccess = 0)
        {
            ContainsText = containsText;
            Text = text;
            _remainingFailures = failuresBeforeSuccess;
        }

        public bool ContainsText { get; }

        public string Text { get; }

        public int ContainsTextCalls { get; private set; }

        public int GetTextCalls { get; private set; }

        public bool ContainsUnicodeText()
        {
            ContainsTextCalls++;
            ThrowIfTransientFailureRemains();
            return ContainsText;
        }

        public string GetUnicodeText()
        {
            GetTextCalls++;
            ThrowIfTransientFailureRemains();
            return Text;
        }

        private void ThrowIfTransientFailureRemains()
        {
            if (_remainingFailures <= 0)
            {
                return;
            }

            _remainingFailures--;
            throw new ExternalException("Clipboard is temporarily unavailable.");
        }
    }

    private sealed class CountingClipboardRetryDelay : IClipboardRetryDelay
    {
        public int WaitCalls { get; private set; }

        public void Wait(TimeSpan delay)
        {
            WaitCalls++;
        }
    }
}
