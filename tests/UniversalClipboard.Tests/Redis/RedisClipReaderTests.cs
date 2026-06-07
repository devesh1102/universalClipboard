using UniversalClipboard.Clips;
using UniversalClipboard.Redis;
using Xunit;

namespace UniversalClipboard.Tests.Redis;

public sealed class RedisClipReaderTests
{
    [Fact]
    public async Task ReadLatestAsyncReadsNewestTextClipFromNamespaceSortedSet()
    {
        var client = new FakeRedisSortedSetReadClient([CreateRecord("newest").ToJson()]);
        var reader = new RedisClipReader(client);

        var result = await reader.ReadLatestAsync("dev");

        Assert.Equal(RedisClipReadDisposition.Found, result.Disposition);
        Assert.Equal("newest", result.Record?.Text);
        Assert.Equal(6, result.TextByteLength);
        Assert.Equal("uc:dev:clips", client.Key);
        Assert.Equal(5, client.MaxMemberCount);
    }

    [Fact]
    public async Task ReadLatestAsyncReturnsEmptyWhenSortedSetHasNoMembers()
    {
        var reader = new RedisClipReader(new FakeRedisSortedSetReadClient([]));

        var result = await reader.ReadLatestAsync("dev");

        Assert.Equal(RedisClipReadDisposition.Empty, result.Disposition);
        Assert.Null(result.Record);
    }

    [Fact]
    public async Task ReadLatestAsyncSkipsInvalidTopMemberAndReturnsNextValidTextClip()
    {
        var valid = CreateRecord("valid").ToJson();
        var reader = new RedisClipReader(new FakeRedisSortedSetReadClient(
            ["not json", CreateRecord("wrong namespace", syncNamespace: "other").ToJson(), valid]));

        var result = await reader.ReadLatestAsync("dev");

        Assert.Equal(RedisClipReadDisposition.Found, result.Disposition);
        Assert.Equal("valid", result.Record?.Text);
    }

    [Fact]
    public async Task ReadLatestAsyncReturnsInvalidClipWithoutLeakingMemberJsonOrText()
    {
        var sensitiveText = "sensitive redis clipboard text";
        var invalidJson = CreateRecord(sensitiveText, syncNamespace: "other").ToJson();
        var reader = new RedisClipReader(new FakeRedisSortedSetReadClient([invalidJson]));

        var result = await reader.ReadLatestAsync("dev");

        Assert.Equal(RedisClipReadDisposition.Empty, result.Disposition);
        Assert.DoesNotContain(sensitiveText, result.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(invalidJson, result.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadRecentAsyncReturnsMultipleValidTextClips()
    {
        var reader = new RedisClipReader(new FakeRedisSortedSetReadClient(
            [
                CreateRecord("first").ToJson(),
                "not json",
                CreateRecord("second").ToJson(),
                CreateRecord("wrong namespace", syncNamespace: "other").ToJson()
            ]));

        var records = await reader.ReadRecentAsync("dev", maxClipCount: 2);

        Assert.Equal(["first", "second"], records.Select(static record => record.Text));
    }

    [Fact]
    public async Task ReadRecentAsyncSkipsFileBundleRecordsUntilFilePasteIsSupported()
    {
        var reader = new RedisClipReader(new FakeRedisSortedSetReadClient(
            [
                CreateFileBundleRecord().ToJson(),
                CreateRecord("text").ToJson()
            ]));

        var records = await reader.ReadRecentAsync("dev", maxClipCount: 1);

        var record = Assert.Single(records);
        Assert.Equal("text", record.Text);
    }

    private static ClipRecord CreateRecord(
        string text,
        string syncNamespace = "dev") => new()
        {
            ClipId = "20250101000000123-0000",
            SyncNamespace = syncNamespace,
            CreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123),
            SourceMachine = "machine",
            Text = text,
            TextByteLength = System.Text.Encoding.UTF8.GetByteCount(text),
            Sha256 = "hash"
        };

    private static ClipRecord CreateFileBundleRecord(
        string syncNamespace = "dev") => new()
        {
            ClipId = "20250101000000123-0001",
            SyncNamespace = syncNamespace,
            CreatedUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_124),
            SourceMachine = "machine",
            Kind = ClipKind.FileBundle,
            ContentType = ClipRecord.FileBundleContentType,
            FileBundle = new FileBundleClipPayload
            {
                BlobName = "dev/20250101000000123-0001/files.zip",
                TotalByteLength = 5,
                FileCount = 1,
                Sha256 = "bundle-hash",
                Files =
                [
                    new FileBundleEntry
                    {
                        RelativePath = "file.txt",
                        ByteLength = 5,
                        Sha256 = "file-hash"
                    }
                ]
            }
        };

    private sealed class FakeRedisSortedSetReadClient(
        IReadOnlyList<string> members) : IRedisSortedSetReadClient
    {
        public string? Key { get; private set; }

        public int MaxMemberCount { get; private set; }

        public Task<IReadOnlyList<string>> ReadLatestMembersAsync(string key, int maxMemberCount)
        {
            Key = key;
            MaxMemberCount = maxMemberCount;
            return Task.FromResult(members);
        }
    }
}
