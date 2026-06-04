using UniversalClipboard.Clipboard;
using Xunit;

namespace UniversalClipboard.Tests.Clipboard;

public sealed class ClipboardUpdateDebouncerTests
{
    [Fact]
    public void ConsumePendingReturnsLatestUpdateOnlyOnce()
    {
        var debouncer = new ClipboardUpdateDebouncer(TimeSpan.FromMilliseconds(50));
        var first = DateTimeOffset.UnixEpoch;
        var second = first.AddMilliseconds(5);

        debouncer.RecordUpdate(first);
        debouncer.RecordUpdate(second);

        Assert.True(debouncer.HasPending);
        Assert.Equal(second, debouncer.ConsumePending());
        Assert.False(debouncer.HasPending);
        Assert.Null(debouncer.ConsumePending());
    }

    [Fact]
    public void ConstructorRequiresPositiveInterval()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClipboardUpdateDebouncer(TimeSpan.Zero));
    }
}
