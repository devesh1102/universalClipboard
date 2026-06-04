using UniversalClipboard.Clips;
using UniversalClipboard.Redis;
using Xunit;

namespace UniversalClipboard.Tests.Redis;

public sealed class RedisClipWriterTests
{
    [Fact]
    public async Task WriteAsyncAddsClipJsonWithTimestampScoreToNamespaceSortedSet()
    {
        var client = new FakeRedisSortedSetClient();
        var writer = new RedisClipWriter(client);
        var record = CreateRecord();

        var result = await writer.WriteAsync(record, new RedisClipWriteOptions());

        var add = Assert.Single(client.Adds);
        Assert.Equal("uc:dev:clips", add.Key);
        Assert.Equal(record.ToJson(), add.Member);
        Assert.Equal(record.Score, add.Score);
        Assert.Equal("uc:dev:clips", result.SortedSetKey);
        Assert.Equal(record.Score, result.Score);
        Assert.Equal(100, result.HistoryLimit);
    }

    [Fact]
    public async Task WriteAsyncTrimsOldestEntriesAfterAddToKeepLatestHistoryLimit()
    {
        var client = new FakeRedisSortedSetClient();
        var writer = new RedisClipWriter(client);

        await writer.WriteAsync(CreateRecord(), new RedisClipWriteOptions(HistoryLimit: 100));

        Assert.Equal(
            ["add:uc:dev:clips", "trim:uc:dev:clips:0:-101"],
            client.OperationOrder);

        var trim = Assert.Single(client.Trims);
        Assert.Equal("uc:dev:clips", trim.Key);
        Assert.Equal(0, trim.StartRank);
        Assert.Equal(-101, trim.StopRank);
    }

    [Fact]
    public async Task WriteAsyncUsesConfiguredHistoryLimitForTrimRange()
    {
        var client = new FakeRedisSortedSetClient();
        var writer = new RedisClipWriter(client);

        var result = await writer.WriteAsync(
            CreateRecord(),
            new RedisClipWriteOptions(HistoryLimit: 3));

        var trim = Assert.Single(client.Trims);
        Assert.Equal(0, trim.StartRank);
        Assert.Equal(-4, trim.StopRank);
        Assert.Equal(3, result.HistoryLimit);
    }

    [Fact]
    public async Task WriteAsyncKeepsLatestHundredEntriesAfterHundredFirstInsert()
    {
        var client = new FakeRedisSortedSetClient();
        var writer = new RedisClipWriter(client);
        var createdUtc = DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_000);
        var first = CreateRecord(
            text: "clip 0",
            clipId: "clip-000",
            createdUtc: createdUtc);
        var second = CreateRecord(
            text: "clip 1",
            clipId: "clip-001",
            createdUtc: createdUtc.AddMilliseconds(1));
        var hundredFirst = CreateRecord(
            text: "clip 100",
            clipId: "clip-100",
            createdUtc: createdUtc.AddMilliseconds(100));

        await writer.WriteAsync(first, new RedisClipWriteOptions(HistoryLimit: 100));
        await writer.WriteAsync(second, new RedisClipWriteOptions(HistoryLimit: 100));
        for (var index = 2; index < 100; index++)
        {
            await writer.WriteAsync(
                CreateRecord(
                    text: $"clip {index}",
                    clipId: $"clip-{index:000}",
                    createdUtc: createdUtc.AddMilliseconds(index)),
                new RedisClipWriteOptions(HistoryLimit: 100));
        }

        await writer.WriteAsync(hundredFirst, new RedisClipWriteOptions(HistoryLimit: 100));

        var members = client.MembersForKey("uc:dev:clips");
        Assert.Equal(100, members.Count);
        Assert.DoesNotContain(first.ToJson(), members);
        Assert.Equal(second.ToJson(), members[0]);
        Assert.Equal(hundredFirst.ToJson(), members[^1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task WriteAsyncRejectsNonPositiveHistoryLimitWithoutWriting(int historyLimit)
    {
        var client = new FakeRedisSortedSetClient();
        var writer = new RedisClipWriter(client);

        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            async () => await writer.WriteAsync(
                CreateRecord("sensitive clipboard text"),
                new RedisClipWriteOptions(historyLimit)));

        Assert.DoesNotContain("sensitive clipboard text", exception.ToString());
        Assert.DoesNotContain("uc:dev:clips", exception.ToString());
        Assert.Empty(client.Adds);
        Assert.Empty(client.Trims);
    }

    [Fact]
    public async Task WriteAsyncHonorsCancellationBeforeWriting()
    {
        var client = new FakeRedisSortedSetClient();
        var writer = new RedisClipWriter(client);
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await writer.WriteAsync(
                CreateRecord(),
                new RedisClipWriteOptions(),
                cancellationTokenSource.Token));

        Assert.Empty(client.Adds);
        Assert.Empty(client.Trims);
    }

    [Fact]
    public async Task WriteAsyncCompletesTrimWhenCancellationOccursAfterAdd()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var client = new FakeRedisSortedSetClient
        {
            OnAdd = cancellationTokenSource.Cancel
        };
        var writer = new RedisClipWriter(client);

        await writer.WriteAsync(
            CreateRecord(),
            new RedisClipWriteOptions(),
            cancellationTokenSource.Token);

        Assert.Single(client.Adds);
        Assert.Single(client.Trims);
    }

    private static ClipRecord CreateRecord(
        string text = "hello",
        string clipId = "20250101000000123-0000",
        DateTimeOffset? createdUtc = null) => new()
    {
        ClipId = clipId,
        SyncNamespace = "dev",
        CreatedUtc = createdUtc ?? DateTimeOffset.FromUnixTimeMilliseconds(1_735_689_600_123),
        SourceMachine = "machine",
        Text = text,
        TextByteLength = text.Length,
        Sha256 = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824"
    };

    private sealed class FakeRedisSortedSetClient : IRedisSortedSetClient
    {
        public List<SortedSetAddCall> Adds { get; } = [];

        public List<SortedSetTrimCall> Trims { get; } = [];

        public List<string> OperationOrder { get; } = [];

        public Action? OnAdd { get; init; }

        private Dictionary<string, List<StoredSortedSetMember>> MembersByKey { get; } = [];

        public IReadOnlyList<string> MembersForKey(string key)
        {
            return MembersByKey.TryGetValue(key, out var members)
                ? members.Select(member => member.Member).ToArray()
                : [];
        }

        public Task SortedSetAddAsync(string key, string member, double score)
        {
            Adds.Add(new SortedSetAddCall(key, member, score));
            OperationOrder.Add($"add:{key}");
            if (!MembersByKey.TryGetValue(key, out var members))
            {
                members = [];
                MembersByKey.Add(key, members);
            }

            members.RemoveAll(existing => existing.Member == member);
            members.Add(new StoredSortedSetMember(member, score));
            members.Sort(static (left, right) =>
            {
                var scoreComparison = left.Score.CompareTo(right.Score);
                return scoreComparison != 0
                    ? scoreComparison
                    : string.CompareOrdinal(left.Member, right.Member);
            });

            OnAdd?.Invoke();
            return Task.CompletedTask;
        }

        public Task SortedSetRemoveRangeByRankAsync(string key, long startRank, long stopRank)
        {
            Trims.Add(new SortedSetTrimCall(key, startRank, stopRank));
            OperationOrder.Add($"trim:{key}:{startRank}:{stopRank}");
            if (!MembersByKey.TryGetValue(key, out var members) || members.Count == 0)
            {
                return Task.CompletedTask;
            }

            var start = NormalizeRank(startRank, members.Count);
            var stop = NormalizeRank(stopRank, members.Count);
            start = Math.Max(0, start);
            stop = Math.Min(members.Count - 1, stop);
            if (start > stop || start >= members.Count || stop < 0)
            {
                return Task.CompletedTask;
            }

            members.RemoveRange((int)start, (int)(stop - start + 1));
            return Task.CompletedTask;
        }

        private static long NormalizeRank(long rank, int count) =>
            rank < 0 ? count + rank : rank;
    }

    private sealed record SortedSetAddCall(string Key, string Member, double Score);

    private sealed record SortedSetTrimCall(string Key, long StartRank, long StopRank);

    private sealed record StoredSortedSetMember(string Member, double Score);
}
