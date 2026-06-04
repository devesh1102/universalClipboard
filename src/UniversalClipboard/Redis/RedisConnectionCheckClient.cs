using StackExchange.Redis;

namespace UniversalClipboard.Redis;

public enum RedisConnectionCheckKind
{
    Read,
    Write
}

public sealed record RedisConnectionCheckResult(
    RedisConnectionCheckKind Kind,
    bool Succeeded,
    string SafeEndpoint,
    IReadOnlyList<string> Errors)
{
    public static RedisConnectionCheckResult Successful(
        RedisConnectionCheckKind kind,
        string safeEndpoint)
        => new(kind, true, safeEndpoint, Array.Empty<string>());

    public static RedisConnectionCheckResult Failed(
        RedisConnectionCheckKind kind,
        string safeEndpoint,
        IEnumerable<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new(kind, false, safeEndpoint, errors.ToArray());
    }
}

public interface IRedisConnectionCheckClient
{
    Task<RedisConnectionCheckResult> CheckReadAsync(
        RedisConnectionOptions connectionOptions,
        string syncNamespace,
        CancellationToken cancellationToken = default);

    Task<RedisConnectionCheckResult> CheckWriteAsync(
        RedisConnectionOptions connectionOptions,
        string syncNamespace,
        CancellationToken cancellationToken = default);
}

public sealed class RedisConnectionCheckClient : IRedisConnectionCheckClient
{
    private static readonly TimeSpan ProbeExpiry = TimeSpan.FromSeconds(30);
    private readonly IRedisConnectionCheckOperations _operations;

    public RedisConnectionCheckClient()
        : this(new StackExchangeRedisConnectionCheckOperations())
    {
    }

    internal RedisConnectionCheckClient(IRedisConnectionCheckOperations operations)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
    }

    public async Task<RedisConnectionCheckResult> CheckReadAsync(
        RedisConnectionOptions connectionOptions,
        string syncNamespace,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionOptions);

        if (!RedisClipSetKey.IsValidNamespace(syncNamespace))
        {
            return InvalidNamespaceResult(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint);
        }

        var sortedSetKey = RedisClipSetKey.ForNamespace(syncNamespace);
        try
        {
            await _operations
                .ReadSortedSetLengthAsync(connectionOptions, sortedSetKey, cancellationToken)
                .ConfigureAwait(false);

            return RedisConnectionCheckResult.Successful(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint);
        }
        catch (RedisConnectionException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis read check could not connect. Verify the endpoint, network access, TLS, and access key."]);
        }
        catch (RedisTimeoutException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis read check timed out. Verify the endpoint and network access."]);
        }
        catch (RedisServerException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis read check was rejected by the server. Verify the access key and command permissions."]);
        }
        catch (RedisCommandException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis read command could not be completed. Verify Redis command permissions."]);
        }
        catch (RedisException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis read check failed. Verify the endpoint, network access, TLS, access key, and command permissions."]);
        }
    }

    public async Task<RedisConnectionCheckResult> CheckWriteAsync(
        RedisConnectionOptions connectionOptions,
        string syncNamespace,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionOptions);

        if (!RedisClipSetKey.IsValidNamespace(syncNamespace))
        {
            return InvalidNamespaceResult(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint);
        }

        var probeKey = $"uc:{syncNamespace}:connection-check:{Guid.NewGuid():N}";
        var probeMember = Guid.NewGuid().ToString("N");
        try
        {
            var probeResult = await _operations
                .WriteProbeAsync(
                    connectionOptions,
                    probeKey,
                    probeMember,
                    ProbeExpiry,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!probeResult.Wrote)
            {
                return RedisConnectionCheckResult.Failed(
                    RedisConnectionCheckKind.Write,
                    connectionOptions.Diagnostics.SafeEndpoint,
                    ["Redis write check could not create the temporary probe key."]);
            }

            if (!probeResult.Deleted)
            {
                var cleanupMessage = probeResult.ExpirySet
                    ? "Redis write check created a temporary probe key but could not remove it. The key has a short expiry."
                    : "Redis write check created a temporary probe key but could not remove it or set an expiry. Delete matching connection-check keys manually if needed.";

                return RedisConnectionCheckResult.Failed(
                    RedisConnectionCheckKind.Write,
                    connectionOptions.Diagnostics.SafeEndpoint,
                    [cleanupMessage]);
            }

            return RedisConnectionCheckResult.Successful(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint);
        }
        catch (RedisConnectionException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis write check could not connect. Verify the endpoint, network access, TLS, and access key."]);
        }
        catch (RedisTimeoutException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis write check timed out. Verify the endpoint and network access."]);
        }
        catch (RedisServerException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis write check was rejected by the server. Verify the access key and command permissions."]);
        }
        catch (RedisCommandException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis write command could not be completed. Verify Redis command permissions."]);
        }
        catch (RedisException)
        {
            return RedisConnectionCheckResult.Failed(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint,
                ["Redis write check failed. Verify the endpoint, network access, TLS, access key, and command permissions."]);
        }
    }

    private static RedisConnectionCheckResult InvalidNamespaceResult(
        RedisConnectionCheckKind kind,
        string safeEndpoint)
        => RedisConnectionCheckResult.Failed(
            kind,
            safeEndpoint,
            ["Sync namespace must be 1-128 characters and contain only letters, digits, '.', '_' or '-'."]);
}

internal interface IRedisConnectionCheckOperations
{
    Task ReadSortedSetLengthAsync(
        RedisConnectionOptions connectionOptions,
        string sortedSetKey,
        CancellationToken cancellationToken);

    Task<RedisProbeWriteResult> WriteProbeAsync(
        RedisConnectionOptions connectionOptions,
        string probeKey,
        string probeMember,
        TimeSpan expiry,
        CancellationToken cancellationToken);
}

internal sealed record RedisProbeWriteResult(bool Wrote, bool ExpirySet, bool Deleted);

internal sealed class StackExchangeRedisConnectionCheckOperations : IRedisConnectionCheckOperations
{
    private const int CheckTimeoutMilliseconds = 5_000;

    public async Task ReadSortedSetLengthAsync(
        RedisConnectionOptions connectionOptions,
        string sortedSetKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = await ConnectAsync(connectionOptions, cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        var database = connection.GetDatabase();
        await database
            .SortedSetLengthAsync(sortedSetKey, double.NegativeInfinity, double.PositiveInfinity, Exclude.None, CommandFlags.None)
            .ConfigureAwait(false);
    }

    public async Task<RedisProbeWriteResult> WriteProbeAsync(
        RedisConnectionOptions connectionOptions,
        string probeKey,
        string probeMember,
        TimeSpan expiry,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var connection = await ConnectAsync(connectionOptions, cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        var database = connection.GetDatabase();
        var wrote = await database
            .SortedSetAddAsync(probeKey, probeMember, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), When.Always, CommandFlags.None)
            .ConfigureAwait(false);
        if (!wrote)
        {
            return new RedisProbeWriteResult(false, false, false);
        }

        var expirySet = false;
        try
        {
            expirySet = await database
                .KeyExpireAsync(probeKey, expiry, CommandFlags.None)
                .ConfigureAwait(false);
        }
        catch (RedisException)
        {
            expirySet = false;
        }

        var deleted = false;
        try
        {
            deleted = await database
                .KeyDeleteAsync(probeKey, CommandFlags.None)
                .ConfigureAwait(false);
        }
        catch (RedisException)
        {
            deleted = false;
        }

        return new RedisProbeWriteResult(true, expirySet, deleted);
    }

    private static async Task<IConnectionMultiplexer> ConnectAsync(
        RedisConnectionOptions connectionOptions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connectionOptions);
        cancellationToken.ThrowIfCancellationRequested();

        var checkConfigurationOptions = connectionOptions.ConfigurationOptions.Clone();
        ApplyCheckTimeouts(checkConfigurationOptions);
        return await ConnectionMultiplexer
            .ConnectAsync(checkConfigurationOptions)
            .ConfigureAwait(false);
    }

    private static void ApplyCheckTimeouts(ConfigurationOptions configurationOptions)
    {
        configurationOptions.AbortOnConnectFail = true;
        configurationOptions.ConnectRetry = 0;
        configurationOptions.ConnectTimeout = CheckTimeoutMilliseconds;
        configurationOptions.SyncTimeout = CheckTimeoutMilliseconds;
        configurationOptions.AsyncTimeout = CheckTimeoutMilliseconds;
    }
}
