using UniversalClipboard.Secrets;

namespace UniversalClipboard.Configuration;

public sealed record RedisConfigurationInput(
    string SyncNamespace,
    string RedisEndpoint,
    string RedisAccessKey);

public sealed record RedisConnectionStringPopulateResult(
    bool Succeeded,
    string SyncNamespace,
    string RedisEndpoint,
    string RedisAccessKey,
    IReadOnlyList<string> Errors)
{
    public static RedisConnectionStringPopulateResult Successful(
        string syncNamespace,
        string redisEndpoint,
        string redisAccessKey)
        => new(true, syncNamespace, redisEndpoint, redisAccessKey, Array.Empty<string>());

    public static RedisConnectionStringPopulateResult Failed(string error)
        => new(false, string.Empty, string.Empty, string.Empty, [error]);
}

public sealed record RedisConfigurationDialogState(
    string SyncNamespace,
    string RedisEndpoint)
{
    public static RedisConfigurationDialogState Empty { get; } = new(string.Empty, string.Empty);
}

public sealed class RedisConfigurationSaveResult
{
    private RedisConfigurationSaveResult(IReadOnlyList<string> errors)
    {
        Errors = errors;
    }

    public static RedisConfigurationSaveResult Successful { get; } = new(Array.Empty<string>());

    public bool Succeeded => Errors.Count == 0;

    public IReadOnlyList<string> Errors { get; }

    public static RedisConfigurationSaveResult Failed(IEnumerable<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new RedisConfigurationSaveResult(errors.ToArray());
    }
}

public sealed class RedisConfigurationPresenter
{
    private readonly IAppConfigStore _configStore;
    private readonly ISecretStore _secretStore;

    public RedisConfigurationPresenter(IAppConfigStore configStore, ISecretStore secretStore)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));
    }

    public async ValueTask<RedisConfigurationDialogState> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        var config = await _configStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        return config is null
            ? RedisConfigurationDialogState.Empty
            : new RedisConfigurationDialogState(config.SyncNamespace, config.RedisEndpoint);
    }

    public async ValueTask<RedisConfigurationSaveResult> SaveAsync(
        RedisConfigurationInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var normalizedEndpoint = Normalize(input.RedisEndpoint);
        var accessKey = Normalize(input.RedisAccessKey);
        var syncNamespace = Normalize(input.SyncNamespace);

        if (RedisEndpointConfiguration.TryParseConnectionString(
                normalizedEndpoint,
                out var connectionStringParts)
            && connectionStringParts is not null)
        {
            normalizedEndpoint = connectionStringParts.RedisEndpoint;
            if (string.IsNullOrWhiteSpace(accessKey))
            {
                accessKey = Normalize(connectionStringParts.RedisAccessKey);
            }

            if (string.IsNullOrWhiteSpace(syncNamespace))
            {
                syncNamespace = RedisEndpointConfiguration.DeriveNamespaceFromEndpoint(normalizedEndpoint);
            }
        }

        var config = new AppConfig
        {
            SyncNamespace = syncNamespace,
            RedisEndpoint = normalizedEndpoint,
            MaxTextBytes = AppConfigDefaults.MaxTextBytes,
            HistoryLimit = AppConfigDefaults.HistoryLimit,
            UploadEnabled = true
        };

        var errors = config.Validate()
            .Issues
            .Select(static issue => issue.Message)
            .ToList();

        if (string.IsNullOrWhiteSpace(accessKey))
        {
            errors.Add("Redis access key is required.");
        }

        if (errors.Count > 0)
        {
            return RedisConfigurationSaveResult.Failed(errors);
        }

        await _secretStore.SaveRedisAccessKeyAsync(accessKey, cancellationToken).ConfigureAwait(false);
        await _configStore.SaveAsync(config, cancellationToken).ConfigureAwait(false);

        return RedisConfigurationSaveResult.Successful;
    }

    public static RedisConnectionStringPopulateResult PopulateFromConnectionString(
        string? connectionString,
        string? currentSyncNamespace = null)
    {
        if (!RedisEndpointConfiguration.TryParseConnectionString(
                Normalize(connectionString),
                out var parts)
            || parts is null)
        {
            return RedisConnectionStringPopulateResult.Failed(
                "Redis connection string could not be parsed.");
        }

        var syncNamespace = Normalize(currentSyncNamespace);
        if (string.IsNullOrWhiteSpace(syncNamespace))
        {
            syncNamespace = RedisEndpointConfiguration.DeriveNamespaceFromEndpoint(parts.RedisEndpoint);
        }

        return RedisConnectionStringPopulateResult.Successful(
            syncNamespace,
            parts.RedisEndpoint,
            Normalize(parts.RedisAccessKey));
    }

    private static string Normalize(string? value) => value?.Trim() ?? string.Empty;
}
