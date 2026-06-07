using System.Text;
using System.Text.Json;
using StackExchange.Redis;
using UniversalClipboard.Clips;

namespace UniversalClipboard.Redis;

public enum RedisClipReadDisposition
{
    Found,
    Empty,
    InvalidClip
}

public sealed class RedisClipReadResult
{
    private RedisClipReadResult(
        RedisClipReadDisposition disposition,
        ClipRecord? record,
        int? textByteLength)
    {
        Disposition = disposition;
        Record = record;
        TextByteLength = textByteLength;
    }

    public RedisClipReadDisposition Disposition { get; }

    public ClipRecord? Record { get; }

    public int? TextByteLength { get; }

    public bool HasRecord => Disposition == RedisClipReadDisposition.Found && Record is not null;

    public static RedisClipReadResult Found(ClipRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new RedisClipReadResult(
            RedisClipReadDisposition.Found,
            record,
            record.TextByteLength);
    }

    public static RedisClipReadResult Empty { get; } =
        new(RedisClipReadDisposition.Empty, record: null, textByteLength: null);

    public static RedisClipReadResult InvalidClip { get; } =
        new(RedisClipReadDisposition.InvalidClip, record: null, textByteLength: null);

    public override string ToString() => $"{Disposition}; bytes={TextByteLength?.ToString() ?? "n/a"}";
}

public sealed class RedisClipReader
{
    private const int DefaultMaxMembersToScan = 5;
    private readonly IRedisSortedSetReadClient _client;

    public RedisClipReader(IConnectionMultiplexer connectionMultiplexer, int database = -1)
        : this(GetDatabase(connectionMultiplexer, database))
    {
    }

    public RedisClipReader(IDatabase database)
        : this(new StackExchangeRedisSortedSetReadClient(database))
    {
    }

    internal RedisClipReader(IRedisSortedSetReadClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<RedisClipReadResult> ReadLatestAsync(
        string syncNamespace,
        CancellationToken cancellationToken = default)
    {
        var records = await ReadRecentAsync(
                syncNamespace,
                maxClipCount: 1,
                cancellationToken)
            .ConfigureAwait(false);

        return records.Count == 0
            ? RedisClipReadResult.Empty
            : RedisClipReadResult.Found(records[0]);
    }

    public async Task<IReadOnlyList<ClipRecord>> ReadRecentAsync(
        string syncNamespace,
        int maxClipCount,
        CancellationToken cancellationToken = default)
    {
        if (!RedisClipSetKey.IsValidNamespace(syncNamespace))
        {
            return [];
        }

        if (maxClipCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxClipCount), "Max clip count must be positive.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var sortedSetKey = RedisClipSetKey.ForNamespace(syncNamespace);
        var members = await _client
            .ReadLatestMembersAsync(
                sortedSetKey,
                Math.Max(maxClipCount, DefaultMaxMembersToScan))
            .ConfigureAwait(false);

        if (members.Count == 0)
        {
            return [];
        }

        var records = new List<ClipRecord>(maxClipCount);
        foreach (var member in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryReadValidTextClip(member, syncNamespace, out var record))
            {
                records.Add(record);
                if (records.Count == maxClipCount)
                {
                    break;
                }
            }
        }

        return records;
    }

    private static bool TryReadValidTextClip(
        string memberJson,
        string syncNamespace,
        out ClipRecord record)
    {
        record = null!;
        try
        {
            var parsedRecord = ClipRecord.FromJson(memberJson);
            if (!string.Equals(parsedRecord.SyncNamespace, syncNamespace, StringComparison.Ordinal)
                || parsedRecord.Kind != ClipKind.Text
                || !string.Equals(parsedRecord.ContentType, ClipRecord.TextPlainContentType, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(parsedRecord.Text)
                || parsedRecord.TextByteLength != Encoding.UTF8.GetByteCount(parsedRecord.Text))
            {
                return false;
            }

            record = parsedRecord;
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static IDatabase GetDatabase(IConnectionMultiplexer connectionMultiplexer, int database)
    {
        ArgumentNullException.ThrowIfNull(connectionMultiplexer);
        return connectionMultiplexer.GetDatabase(database);
    }
}

internal interface IRedisSortedSetReadClient
{
    Task<IReadOnlyList<string>> ReadLatestMembersAsync(string key, int maxMemberCount);
}

internal sealed class StackExchangeRedisSortedSetReadClient : IRedisSortedSetReadClient
{
    private readonly IDatabase _database;

    public StackExchangeRedisSortedSetReadClient(IDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    public async Task<IReadOnlyList<string>> ReadLatestMembersAsync(string key, int maxMemberCount)
    {
        var values = await _database
            .SortedSetRangeByRankAsync(key, 0, maxMemberCount - 1, Order.Descending, CommandFlags.None)
            .ConfigureAwait(false);

        return values
            .Where(static value => value.HasValue)
            .Select(static value => value.ToString())
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
    }
}
