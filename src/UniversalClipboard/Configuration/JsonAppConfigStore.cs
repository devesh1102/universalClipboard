using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalClipboard.Configuration;

public sealed class JsonAppConfigStore : IAppConfigStore
{
    public const string AppDirectoryName = "UniversalClipboard";
    public const string ConfigFileName = "config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true
    };

    private readonly string _configPath;

    public JsonAppConfigStore()
        : this(DefaultConfigPath)
    {
    }

    public JsonAppConfigStore(string configPath)
    {
        if (string.IsNullOrWhiteSpace(configPath))
        {
            throw new ArgumentException("Config path is required.", nameof(configPath));
        }

        _configPath = configPath;
    }

    public static string DefaultConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppDirectoryName,
        ConfigFileName);

    public string ConfigPath => _configPath;

    public async ValueTask<AppConfig?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_configPath))
        {
            return null;
        }

        AppConfigDocument? document;
        try
        {
            await using var stream = new FileStream(
                _configPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true);

            document = await JsonSerializer.DeserializeAsync<AppConfigDocument>(
                stream,
                JsonOptions,
                cancellationToken);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Configuration file '{_configPath}' contains invalid JSON or unsupported fields.",
                exception);
        }

        if (document is null)
        {
            throw new InvalidDataException($"Configuration file '{_configPath}' is empty.");
        }

        var config = document.ToConfig();
        var result = config.Validate();
        if (!result.IsValid)
        {
            throw new AppConfigValidationException(result);
        }

        return config;
    }

    public async ValueTask SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        var result = config.Validate();
        if (!result.IsValid)
        {
            throw new AppConfigValidationException(result);
        }

        var directory = Path.GetDirectoryName(_configPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var stream = new FileStream(
            _configPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true);

        await JsonSerializer.SerializeAsync(
            stream,
            AppConfigDocument.FromConfig(config),
            JsonOptions,
            cancellationToken);

        await stream.FlushAsync(cancellationToken);
    }

    private sealed record AppConfigDocument
    {
        public string SyncNamespace { get; init; } = string.Empty;

        public string RedisEndpoint { get; init; } = string.Empty;

        public int MaxTextBytes { get; init; } = AppConfigDefaults.MaxTextBytes;

        public int HistoryLimit { get; init; } = AppConfigDefaults.HistoryLimit;

        public string HistoryHotkey { get; init; } = AppConfigDefaults.HistoryHotkey;

        public bool UploadEnabled { get; init; } = AppConfigDefaults.UploadEnabled;

        public bool SystemClipboardSyncEnabled { get; init; } =
            AppConfigDefaults.SystemClipboardSyncEnabled;

        public int SystemClipboardSyncIntervalSeconds { get; init; } =
            AppConfigDefaults.SystemClipboardSyncIntervalSeconds;

        public static AppConfigDocument FromConfig(AppConfig config) => new()
        {
            SyncNamespace = config.SyncNamespace,
            RedisEndpoint = config.RedisEndpoint,
            MaxTextBytes = config.MaxTextBytes,
            HistoryLimit = config.HistoryLimit,
            HistoryHotkey = config.HistoryHotkey,
            UploadEnabled = config.UploadEnabled,
            SystemClipboardSyncEnabled = config.SystemClipboardSyncEnabled,
            SystemClipboardSyncIntervalSeconds = config.SystemClipboardSyncIntervalSeconds
        };

        public AppConfig ToConfig() => new()
        {
            SyncNamespace = SyncNamespace,
            RedisEndpoint = RedisEndpoint,
            MaxTextBytes = MaxTextBytes,
            HistoryLimit = HistoryLimit,
            HistoryHotkey = HistoryHotkey,
            UploadEnabled = UploadEnabled,
            SystemClipboardSyncEnabled = SystemClipboardSyncEnabled,
            SystemClipboardSyncIntervalSeconds = SystemClipboardSyncIntervalSeconds
        };
    }
}
