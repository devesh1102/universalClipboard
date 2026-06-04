using UniversalClipboard.Hashing;
using UniversalClipboard.Uploads;
using Xunit;

namespace UniversalClipboard.Tests.Uploads;

public sealed class InMemoryClipboardUploadDeduplicationTrackerTests
{
    private readonly IClipHashProvider _hashProvider = new Sha256ClipHashProvider();

    [Fact]
    public void IsDuplicateHashReturnsFalseBeforeAnySuccessfulUpload()
    {
        var tracker = new InMemoryClipboardUploadDeduplicationTracker();

        Assert.False(tracker.IsDuplicateHash(Hash("hello")));
    }

    [Fact]
    public void RecordSuccessfulUploadHashMakesOnlyThatHashDuplicate()
    {
        var tracker = new InMemoryClipboardUploadDeduplicationTracker();
        var hash = Hash("hello");

        tracker.RecordSuccessfulUploadHash(hash);

        Assert.True(tracker.IsDuplicateHash(hash));
        Assert.False(tracker.IsDuplicateHash(Hash("different")));
    }

    [Theory]
    [InlineData("hello ")]
    [InlineData("hello\n")]
    [InlineData("hello\r\n")]
    [InlineData("HELLO")]
    public void IsDuplicateHashUsesExactTextHashWithoutNormalization(string variant)
    {
        var tracker = new InMemoryClipboardUploadDeduplicationTracker();

        tracker.RecordSuccessfulUploadHash(Hash("hello"));

        Assert.False(tracker.IsDuplicateHash(Hash(variant)));
    }

    [Fact]
    public void IsDuplicateHashSupportsEmojiAndMultilineExactText()
    {
        var tracker = new InMemoryClipboardUploadDeduplicationTracker();
        const string text = "😀\r\nsecond line\nthird";

        tracker.RecordSuccessfulUploadHash(Hash(text));

        Assert.True(tracker.IsDuplicateHash(Hash(text)));
        Assert.False(tracker.IsDuplicateHash(Hash("😀\nsecond line\nthird")));
    }

    [Fact]
    public void RecordUploadResultUpdatesOnlyAfterSuccessfulUploadAndTracksLastSuccessfulHash()
    {
        var tracker = new InMemoryClipboardUploadDeduplicationTracker();
        var firstHash = Hash("hello");
        var skippedHash = Hash("hello ");
        var failedHash = Hash("HELLO");

        tracker.RecordUploadResult(firstHash, ClipboardUploadResult.Uploaded("clip-1", 5));
        tracker.RecordUploadResult(skippedHash, ClipboardUploadResult.Skipped(ClipboardUploadSkipReason.Duplicate, 6));
        tracker.RecordUploadResult(failedHash, ClipboardUploadResult.Failed(ClipboardUploadFailureReason.RedisUnavailable, 5));

        Assert.True(tracker.IsDuplicateHash(firstHash));
        Assert.False(tracker.IsDuplicateHash(skippedHash));
        Assert.False(tracker.IsDuplicateHash(failedHash));

        tracker.RecordUploadResult(skippedHash, ClipboardUploadResult.Uploaded("clip-2", 6));

        Assert.False(tracker.IsDuplicateHash(firstHash));
        Assert.True(tracker.IsDuplicateHash(skippedHash));
    }

    private string Hash(string text) => _hashProvider.ComputeSha256Hex(text);
}
