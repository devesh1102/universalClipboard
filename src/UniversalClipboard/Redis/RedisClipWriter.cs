using StackExchange.Redis;
using UniversalClipboard.Clips;

namespace UniversalClipboard.Redis;

public sealed class RedisClipWriter : IRedisClipWriter
{
    private readonly IRedisSortedSetClient _client;

    public RedisClipWriter(IConnectionMultiplexer connectionMultiplexer, int database = -1)
        : this(GetDatabase(connectionMultiplexer, database))
    {
    }

    public RedisClipWriter(IDatabase database)
        : this(new StackExchangeRedisSortedSetClient(database))
    {
    }

    internal RedisClipWriter(IRedisSortedSetClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<RedisClipWriteResult> WriteAsync(
        ClipRecord record,
        RedisClipWriteOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(options);

        if (options.HistoryLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "Redis clip history limit must be greater than zero.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var sortedSetKey = RedisClipSetKey.ForNamespace(record.SyncNamespace);
        var score = record.Score;
        var memberJson = record.ToJson();
        var trimStopRank = -(options.HistoryLimit + 1L);

        await _client.SortedSetAddAsync(
            sortedSetKey,
            memberJson,
            score).ConfigureAwait(false);

        await _client.SortedSetRemoveRangeByRankAsync(
            sortedSetKey,
            startRank: 0,
            stopRank: trimStopRank).ConfigureAwait(false);

        return new RedisClipWriteResult(sortedSetKey, score, options.HistoryLimit);
    }

    private static IDatabase GetDatabase(IConnectionMultiplexer connectionMultiplexer, int database)
    {
        ArgumentNullException.ThrowIfNull(connectionMultiplexer);

        return connectionMultiplexer.GetDatabase(database);
    }
}

internal interface IRedisSortedSetClient
{
    Task SortedSetAddAsync(string key, string member, double score);

    Task SortedSetRemoveRangeByRankAsync(string key, long startRank, long stopRank);
}

internal sealed class StackExchangeRedisSortedSetClient : IRedisSortedSetClient
{
    private readonly IDatabase _database;

    public StackExchangeRedisSortedSetClient(IDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    public Task SortedSetAddAsync(string key, string member, double score) =>
        _database.SortedSetAddAsync(key, member, score, When.Always, CommandFlags.None);

    public Task SortedSetRemoveRangeByRankAsync(string key, long startRank, long stopRank) =>
        _database.SortedSetRemoveRangeByRankAsync(key, startRank, stopRank, CommandFlags.None);
}
