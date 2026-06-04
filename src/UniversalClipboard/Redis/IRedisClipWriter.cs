using UniversalClipboard.Clips;

namespace UniversalClipboard.Redis;

public interface IRedisClipWriter
{
    Task<RedisClipWriteResult> WriteAsync(
        ClipRecord record,
        RedisClipWriteOptions options,
        CancellationToken cancellationToken = default);
}
