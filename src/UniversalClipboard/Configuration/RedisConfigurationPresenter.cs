using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using UniversalClipboard.Hotkeys;

namespace UniversalClipboard.Configuration;

public sealed record RedisConfigurationInput(
    string SyncNamespace,
    string RedisEndpoint,
    string RedisAccessKey,
    string HistoryHotkey = AppConfigDefaults.HistoryHotkey);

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
    string RedisEndpoint,
    string HistoryHotkey)
{
    public static RedisConfigurationDialogState Empty { get; } =
        new(string.Empty, string.Empty, AppConfigDefaults.HistoryHotkey);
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
    private readonly IRedisConnectionCheckClient _connectionCheckClient;

    public RedisConfigurationPresenter(IAppConfigStore configStore, ISecretStore secretStore)
        : this(configStore, secretStore, new RedisConnectionCheckClient())
    {
    }

    public RedisConfigurationPresenter(
        IAppConfigStore configStore,
        ISecretStore secretStore,
        IRedisConnectionCheckClient connectionCheckClient)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));
        _connectionCheckClient = connectionCheckClient
            ?? throw new ArgumentNullException(nameof(connectionCheckClient));
    }

    public async ValueTask<RedisConfigurationDialogState> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        var config = await _configStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        return config is null
            ? RedisConfigurationDialogState.Empty
            : new RedisConfigurationDialogState(
                config.SyncNamespace,
                config.RedisEndpoint,
                KeyboardHotkey.NormalizeOrDefault(config.HistoryHotkey));
    }

    public async ValueTask<RedisConfigurationSaveResult> SaveAsync(
        RedisConfigurationInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var existingConfig = await LoadExistingConfigOrNullAsync(cancellationToken)
            .ConfigureAwait(false);
        var preparedInput = PrepareInput(input, existingConfig);
        if (preparedInput.Errors.Count > 0)
        {
            return RedisConfigurationSaveResult.Failed(preparedInput.Errors);
        }

        await _secretStore
            .SaveRedisAccessKeyAsync(preparedInput.RedisAccessKey, cancellationToken)
            .ConfigureAwait(false);
        await _configStore
            .SaveAsync(preparedInput.Config, cancellationToken)
            .ConfigureAwait(false);

        return RedisConfigurationSaveResult.Successful;
    }

    public ValueTask<RedisConnectionCheckResult> CheckReadAsync(
        RedisConfigurationInput input,
        CancellationToken cancellationToken = default)
        => CheckAsync(input, RedisConnectionCheckKind.Read, cancellationToken);

    public ValueTask<RedisConnectionCheckResult> CheckWriteAsync(
        RedisConfigurationInput input,
        CancellationToken cancellationToken = default)
        => CheckAsync(input, RedisConnectionCheckKind.Write, cancellationToken);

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

    private async ValueTask<RedisConnectionCheckResult> CheckAsync(
        RedisConfigurationInput input,
        RedisConnectionCheckKind kind,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var preparedInput = PrepareInput(input);
        if (preparedInput.Errors.Count > 0)
        {
            return RedisConnectionCheckResult.Failed(kind, string.Empty, preparedInput.Errors);
        }

        try
        {
            var optionsFactory = new RedisConnectionOptionsFactory(
                new EphemeralRedisAccessKeySecretStore(preparedInput.RedisAccessKey));
            var connectionOptions = await optionsFactory
                .CreateAsync(preparedInput.Config, cancellationToken)
                .ConfigureAwait(false);

            return kind == RedisConnectionCheckKind.Read
                ? await _connectionCheckClient
                    .CheckReadAsync(
                        connectionOptions,
                        preparedInput.Config.SyncNamespace,
                        cancellationToken)
                    .ConfigureAwait(false)
                : await _connectionCheckClient
                    .CheckWriteAsync(
                        connectionOptions,
                        preparedInput.Config.SyncNamespace,
                        cancellationToken)
                    .ConfigureAwait(false);
        }
        catch (AppConfigValidationException exception)
        {
            return RedisConnectionCheckResult.Failed(
                kind,
                string.Empty,
                exception.Result.Issues.Select(static issue => issue.Message));
        }
        catch (RedisConnectionOptionsException exception)
        {
            return RedisConnectionCheckResult.Failed(
                kind,
                string.Empty,
                [exception.Message]);
        }
    }

    private async ValueTask<AppConfig?> LoadExistingConfigOrNullAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            return await _configStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (AppConfigValidationException)
        {
            return null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static PreparedRedisConfigurationInput PrepareInput(
        RedisConfigurationInput input,
        AppConfig? existingConfig = null)
    {
        var normalizedEndpoint = Normalize(input.RedisEndpoint);
        var accessKey = Normalize(input.RedisAccessKey);
        var syncNamespace = Normalize(input.SyncNamespace);
        var historyHotkey = KeyboardHotkey.NormalizeOrDefault(input.HistoryHotkey);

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
                syncNamespace = RedisEndpointConfiguration
                    .DeriveNamespaceFromEndpoint(normalizedEndpoint);
            }
        }

        var config = new AppConfig
        {
            SyncNamespace = syncNamespace,
            RedisEndpoint = normalizedEndpoint,
            MaxTextBytes = AppConfigDefaults.MaxTextBytes,
            HistoryLimit = AppConfigDefaults.HistoryLimit,
            HistoryHotkey = historyHotkey,
            UploadEnabled = true,
            SystemClipboardSyncEnabled = existingConfig?.SystemClipboardSyncEnabled
                ?? AppConfigDefaults.SystemClipboardSyncEnabled,
            SystemClipboardSyncIntervalSeconds = existingConfig?.SystemClipboardSyncIntervalSeconds
                ?? AppConfigDefaults.SystemClipboardSyncIntervalSeconds
        };

        var errors = config.Validate()
            .Issues
            .Select(static issue => issue.Message)
            .ToList();

        if (string.IsNullOrWhiteSpace(accessKey))
        {
            errors.Add("Redis access key is required.");
        }

        if (!KeyboardHotkey.TryParse(input.HistoryHotkey, out _))
        {
            errors.Add("History hotkey must include at least one modifier and one key, for example Alt+V.");
        }

        return new PreparedRedisConfigurationInput(config, accessKey, errors);
    }

    private sealed record PreparedRedisConfigurationInput(
        AppConfig Config,
        string RedisAccessKey,
        IReadOnlyList<string> Errors);

    private sealed class EphemeralRedisAccessKeySecretStore(string redisAccessKey) : ISecretStore
    {
        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult<string?>(redisAccessKey);

        public ValueTask SaveRedisAccessKeyAsync(
            string accessKey,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
