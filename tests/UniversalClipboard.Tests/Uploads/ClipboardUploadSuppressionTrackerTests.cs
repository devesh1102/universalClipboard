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

    [Fact]
    public void MultipleSuppressedTextsAreBothSuppressed()
    {
        var clock = new MutableClock(DateTimeOffset.UnixEpoch);
        var tracker = new ClipboardUploadSuppressionTracker(
            new Sha256ClipHashProvider(),
            clock,
            TimeSpan.FromSeconds(5));

        tracker.SuppressText("first item");
        tracker.SuppressText("second item");

        Assert.True(tracker.ShouldSuppress(Candidate("first item")));
        Assert.True(tracker.ShouldSuppress(Candidate("second item")));
    }

    [Fact]
    public void ExpiredSuppressionDoesNotClearNewerSuppression()
    {
        var clock = new MutableClock(DateTimeOffset.UnixEpoch);
        var tracker = new ClipboardUploadSuppressionTracker(
            new Sha256ClipHashProvider(),
            clock,
            TimeSpan.FromSeconds(5));

        // Suppress "first item" at t=0 (expires at t=5)
        tracker.SuppressText("first item");

        // Advance clock to t=3, suppress "second item" (expires at t=8)
        clock.UtcNow = clock.UtcNow.AddSeconds(3);
        tracker.SuppressText("second item");

        // Advance clock to t=6: "first item" has expired, "second item" still valid
        clock.UtcNow = clock.UtcNow.AddSeconds(3);

        Assert.False(tracker.ShouldSuppress(Candidate("first item")));
        Assert.True(tracker.ShouldSuppress(Candidate("second item")));
    }

    [Fact]
    public void ClearRemovesAllPendingSuppressions()
    {
        var tracker = new ClipboardUploadSuppressionTracker(
            new Sha256ClipHashProvider(),
            new MutableClock(DateTimeOffset.UnixEpoch),
            TimeSpan.FromSeconds(5));

        tracker.SuppressText("first item");
        tracker.SuppressText("second item");
        tracker.Clear();

        Assert.False(tracker.ShouldSuppress(Candidate("first item")));
        Assert.False(tracker.ShouldSuppress(Candidate("second item")));
    }

    private static ClipboardTextCandidate Candidate(string text) =>
        new(text, DateTimeOffset.UnixEpoch);

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}
