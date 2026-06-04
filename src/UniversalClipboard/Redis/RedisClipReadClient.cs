using StackExchange.Redis;
using UniversalClipboard.Clips;

namespace UniversalClipboard.Redis;

public interface IRedisClipReadClient
{
    Task<IReadOnlyList<ClipRecord>> ReadRecentAsync(
        RedisConnectionOptions connectionOptions,
        string syncNamespace,
        int maxClipCount,
        CancellationToken cancellationToken = default);
}

public sealed class RedisClipReadClient : IRedisClipReadClient
{
    public async Task<IReadOnlyList<ClipRecord>> ReadRecentAsync(
        RedisConnectionOptions connectionOptions,
        string syncNamespace,
        int maxClipCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionOptions);

        cancellationToken.ThrowIfCancellationRequested();
        using var connection = await ConnectionMultiplexer
            .ConnectAsync(connectionOptions.ConfigurationOptions)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        var reader = new RedisClipReader(connection);
        return await reader
            .ReadRecentAsync(syncNamespace, maxClipCount, cancellationToken)
            .ConfigureAwait(false);
    }
}
