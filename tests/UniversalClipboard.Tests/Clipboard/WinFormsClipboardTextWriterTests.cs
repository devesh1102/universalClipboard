using System.Runtime.InteropServices;
using UniversalClipboard.Clipboard;
using Xunit;

namespace UniversalClipboard.Tests.Clipboard;

public sealed class WinFormsClipboardTextWriterTests
{
    [Fact]
    public async Task TryWriteTextAsyncWritesUnicodeText()
    {
        var target = new FakeClipboardTextTarget();
        var writer = CreateWriter(target);

        var result = await writer.TryWriteTextAsync("hello");

        Assert.True(result.Succeeded);
        Assert.Equal(["hello"], target.Writes);
    }

    [Fact]
    public async Task TryWriteTextAsyncRetriesTransientClipboardLock()
    {
        var target = new FakeClipboardTextTarget(failuresBeforeSuccess: 1);
        var delay = new CountingClipboardRetryDelay();
        var writer = CreateWriter(target, delay);

        var result = await writer.TryWriteTextAsync("hello");

        Assert.True(result.Succeeded);
        Assert.Equal(2, target.WriteAttempts);
        Assert.Equal(1, delay.WaitCalls);
    }

    [Fact]
    public async Task TryWriteTextAsyncFailsWhenRetryAttemptsAreExhausted()
    {
        var target = new FakeClipboardTextTarget(failuresBeforeSuccess: 10);
        var writer = CreateWriter(target);

        var result = await writer.TryWriteTextAsync("sensitive text");

        Assert.False(result.Succeeded);
        Assert.Empty(target.Writes);
    }

    [Fact]
    public async Task TryWriteTextAsyncSkipsWriteWhenGuardReturnsFalse()
    {
        var target = new FakeClipboardTextTarget();
        var writer = CreateWriter(target);

        var result = await writer.TryWriteTextAsync("hello", shouldWrite: () => false);

        Assert.False(result.Succeeded);
        Assert.True(result.WasSkipped);
        Assert.Empty(target.Writes);
        Assert.Equal(1, target.WriteAttempts);
    }

    private static WinFormsClipboardTextWriter CreateWriter(
        FakeClipboardTextTarget target,
        IClipboardRetryDelay? retryDelay = null) =>
        new(
            target,
            WinFormsClipboardTextWriter.DefaultMaxAttempts,
            TimeSpan.Zero,
            retryDelay ?? new CountingClipboardRetryDelay());

    private sealed class FakeClipboardTextTarget(int failuresBeforeSuccess = 0) : IClipboardTextTarget
    {
        private int _remainingFailures = failuresBeforeSuccess;

        public List<string> Writes { get; } = [];

        public int WriteAttempts { get; private set; }

        public ClipboardTextWriteResult SetUnicodeText(string text, Func<bool>? shouldWrite)
        {
            WriteAttempts++;
            if (shouldWrite is not null && !shouldWrite())
            {
                return ClipboardTextWriteResult.Skipped;
            }

            if (_remainingFailures > 0)
            {
                _remainingFailures--;
                throw new ExternalException("Clipboard is temporarily unavailable.");
            }

            Writes.Add(text);
            return ClipboardTextWriteResult.Successful;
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
