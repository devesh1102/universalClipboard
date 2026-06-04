using UniversalClipboard.Configuration;

namespace UniversalClipboard.Redis;

public sealed record RedisClipWriteOptions(int HistoryLimit = AppConfigDefaults.HistoryLimit);

public sealed record RedisClipWriteResult(string SortedSetKey, long Score, int HistoryLimit);
