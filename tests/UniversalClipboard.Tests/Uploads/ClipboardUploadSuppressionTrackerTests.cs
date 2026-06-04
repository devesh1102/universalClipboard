using UniversalClipboard.Clipboard;
using UniversalClipboard.Hashing;
using UniversalClipboard.SystemServices;
using UniversalClipboard.Uploads;
using Xunit;

namespace UniversalClipboard.Tests.Uploads;

public sealed class ClipboardUploadSuppressionTrackerTests
{
    [Fact]
    public void ShouldSuppressSuppressesMatchingTextForEntireWindow()
    {
        var clock = new MutableClock(DateTimeOffset.UnixEpoch);
        var tracker = new ClipboardUploadSuppressionTracker(
            new Sha256ClipHashProvider(),
            clock,
            TimeSpan.FromSeconds(5));

        tracker.SuppressText("downloaded text");

        Assert.True(tracker.ShouldSuppress(Candidate("downloaded text")));
        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        Assert.True(tracker.ShouldSuppress(Candidate("downloaded text")));
    }

    [Fact]
    public void ShouldSuppressDoesNotSuppressDifferentOrExpiredText()
    {
        var clock = new MutableClock(DateTimeOffset.UnixEpoch);
        var tracker = new ClipboardUploadSuppressionTracker(
            new Sha256ClipHashProvider(),
            clock,
            TimeSpan.FromSeconds(5));

        tracker.SuppressText("downloaded text");

        Assert.False(tracker.ShouldSuppress(Candidate("different text")));
        clock.UtcNow = clock.UtcNow.AddSeconds(6);
        Assert.False(tracker.ShouldSuppress(Candidate("downloaded text")));
    }

    [Fact]
    public void ClearRemovesPendingSuppression()
    {
        var tracker = new ClipboardUploadSuppressionTracker(
            new Sha256ClipHashProvider(),
            new MutableClock(DateTimeOffset.UnixEpoch),
            TimeSpan.FromSeconds(5));

        tracker.SuppressText("downloaded text");
        tracker.Clear();

        Assert.False(tracker.ShouldSuppress(Candidate("downloaded text")));
    }

    private static ClipboardTextCandidate Candidate(string text) =>
        new(text, DateTimeOffset.UnixEpoch);

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}
