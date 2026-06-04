using StackExchange.Redis;
using UniversalClipboard.Clips;

namespace UniversalClipboard.Redis;

public interface IRedisClipUploadClient
{
    Task WriteAsync(
        ClipRecord record,
        RedisConnectionOptions connectionOptions,
        RedisClipWriteOptions writeOptions,
        CancellationToken cancellationToken = default);
}

public sealed class RedisClipUploadClient : IRedisClipUploadClient
{
    public async Task WriteAsync(
        ClipRecord record,
        RedisConnectionOptions connectionOptions,
        RedisClipWriteOptions writeOptions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(connectionOptions);
        ArgumentNullException.ThrowIfNull(writeOptions);

        cancellationToken.ThrowIfCancellationRequested();

        using var connection = await ConnectionMultiplexer
            .ConnectAsync(connectionOptions.ConfigurationOptions)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        var writer = new RedisClipWriter(connection);
        await writer.WriteAsync(record, writeOptions, cancellationToken).ConfigureAwait(false);
    }
}
