using UniversalClipboard.Configuration;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using Xunit;

namespace UniversalClipboard.Tests.Configuration;

public sealed class RedisConfigurationPresenterTests
{
    [Fact]
    public async Task SaveAsyncStoresNonSecretConfigAndAccessKeySeparately()
    {
        var configPath = CreateConfigPath();
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(new JsonAppConfigStore(configPath), secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            " phase1a ",
            " example.redis.cache.windows.net:6380 ",
            " stored-access-key "));

        Assert.True(result.Succeeded);
        Assert.Equal("stored-access-key", secretStore.SavedAccessKey);

        var json = await File.ReadAllTextAsync(configPath);
        Assert.Contains("\"syncNamespace\": \"phase1a\"", json);
        Assert.Contains("\"redisEndpoint\": \"example.redis.cache.windows.net:6380\"", json);
        Assert.DoesNotContain("stored-access-key", json);
        Assert.DoesNotContain("accessKey", json, StringComparison.OrdinalIgnoreCase);

        var savedConfig = await new JsonAppConfigStore(configPath).LoadAsync();
        Assert.NotNull(savedConfig);
        Assert.Equal("phase1a", savedConfig.SyncNamespace);
        Assert.Equal("example.redis.cache.windows.net:6380", savedConfig.RedisEndpoint);
        Assert.Equal(AppConfigDefaults.HistoryHotkey, savedConfig.HistoryHotkey);
        Assert.True(savedConfig.UploadEnabled);
        Assert.False(savedConfig.SystemClipboardSyncEnabled);
        Assert.Equal(
            AppConfigDefaults.SystemClipboardSyncIntervalSeconds,
            savedConfig.SystemClipboardSyncIntervalSeconds);
        Assert.Equal(AppConfigDefaults.MaxTextBytes, savedConfig.MaxTextBytes);
        Assert.Equal(AppConfigDefaults.HistoryLimit, savedConfig.HistoryLimit);
    }

    [Fact]
    public async Task SaveAsyncPreservesSystemClipboardSyncPreference()
    {
        var configStore = new FakeConfigStore
        {
            LoadedConfig = new AppConfig
            {
                SystemClipboardSyncEnabled = true,
                SystemClipboardSyncIntervalSeconds = 30
            }
        };
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            "phase1a",
            "example.redis.cache.windows.net:6380",
            "stored-access-key"));

        Assert.True(result.Succeeded);
        Assert.True(configStore.SavedConfig?.SystemClipboardSyncEnabled);
        Assert.Equal(30, configStore.SavedConfig?.SystemClipboardSyncIntervalSeconds);
    }

    [Fact]
    public async Task SaveAsyncAcceptsFullConnectionStringAndStoresSanitizedConfig()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            string.Empty,
            "sample.redis.cache.windows.net:6380,password=connection-secret,ssl=True,abortConnect=False",
            string.Empty));

        Assert.True(result.Succeeded);
        Assert.NotNull(configStore.SavedConfig);
        Assert.Equal("sample", configStore.SavedConfig.SyncNamespace);
        Assert.Equal("sample.redis.cache.windows.net:6380", configStore.SavedConfig.RedisEndpoint);
        Assert.Equal("connection-secret", secretStore.SavedAccessKey);
    }

    [Fact]
    public async Task SaveAsyncLetsExplicitAccessKeyOverrideConnectionStringKey()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            "phase1a",
            "sample.redis.cache.windows.net:6380,password=connection-secret,ssl=True",
            "explicit-secret"));

        Assert.True(result.Succeeded);
        Assert.Equal("phase1a", configStore.SavedConfig?.SyncNamespace);
        Assert.Equal("sample.redis.cache.windows.net:6380", configStore.SavedConfig?.RedisEndpoint);
        Assert.Equal("explicit-secret", secretStore.SavedAccessKey);
    }

    [Fact]
    public async Task SaveAsyncStoresConfiguredHistoryHotkey()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            "phase1a",
            "sample.redis.cache.windows.net:6380",
            "secret",
            "Ctrl+Shift+V"));

        Assert.True(result.Succeeded);
        Assert.Equal("Ctrl+Shift+V", configStore.SavedConfig?.HistoryHotkey);
    }

    [Fact]
    public async Task SaveAsyncRejectsInvalidHistoryHotkeyWithoutSaving()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            "phase1a",
            "sample.redis.cache.windows.net:6380",
            "secret",
            "V"));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Contains("History hotkey", StringComparison.Ordinal));
        Assert.Null(configStore.SavedConfig);
        Assert.Null(secretStore.SavedAccessKey);
    }

    [Fact]
    public void PopulateFromConnectionStringReturnsEndpointKeyAndDerivedNamespace()
    {
        var result = RedisConfigurationPresenter.PopulateFromConnectionString(
            "sample.redis.cache.windows.net:6380,password=connection-secret,ssl=True",
            currentSyncNamespace: string.Empty);

        Assert.True(result.Succeeded);
        Assert.Equal("sample", result.SyncNamespace);
        Assert.Equal("sample.redis.cache.windows.net:6380", result.RedisEndpoint);
        Assert.Equal("connection-secret", result.RedisAccessKey);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void PopulateFromConnectionStringParsesRedisUri()
    {
        var result = RedisConfigurationPresenter.PopulateFromConnectionString(
            "rediss://:connection-secret@sample.redis.cache.windows.net:6380",
            currentSyncNamespace: "kept");

        Assert.True(result.Succeeded);
        Assert.Equal("kept", result.SyncNamespace);
        Assert.Equal("sample.redis.cache.windows.net:6380", result.RedisEndpoint);
        Assert.Equal("connection-secret", result.RedisAccessKey);
    }

    [Fact]
    public async Task SaveAsyncRejectsUnparseableSecretBearingEndpointWithoutEchoingSecret()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            "phase1a",
            "password=super-secret",
            "stored-access-key"));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Contains("must not contain access keys", StringComparison.Ordinal));
        Assert.All(result.Errors, error =>
        {
            Assert.DoesNotContain("super-secret", error);
            Assert.DoesNotContain("password=super-secret", error, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("stored-access-key", error);
        });
        Assert.Null(configStore.SavedConfig);
        Assert.Null(secretStore.SavedAccessKey);
    }

    [Fact]
    public async Task SaveAsyncRequiresAccessKeyWithoutSavingConfig()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore);

        var result = await presenter.SaveAsync(new RedisConfigurationInput(
            "phase1a",
            "example.redis.cache.windows.net:6380",
            " "));

        Assert.False(result.Succeeded);
        Assert.Contains("Redis access key is required.", result.Errors);
        Assert.Null(configStore.SavedConfig);
        Assert.Null(secretStore.SavedAccessKey);
    }

    [Fact]
    public async Task LoadAsyncReturnsOnlyNonSecretConfigFields()
    {
        var configStore = new FakeConfigStore
        {
            LoadedConfig = new AppConfig
            {
                SyncNamespace = "phase1a",
                RedisEndpoint = "example.redis.cache.windows.net:6380",
                UploadEnabled = true
            }
        };
        var presenter = new RedisConfigurationPresenter(configStore, new FakeSecretStore("stored-access-key"));

        var state = await presenter.LoadAsync();

        Assert.Equal("phase1a", state.SyncNamespace);
        Assert.Equal("example.redis.cache.windows.net:6380", state.RedisEndpoint);
        Assert.Equal(AppConfigDefaults.HistoryHotkey, state.HistoryHotkey);
        Assert.DoesNotContain("stored-access-key", state.ToString());
    }

    [Fact]
    public async Task CheckReadAsyncAcceptsFullConnectionStringWithoutSavingConfigOrSecret()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var checkClient = new FakeRedisConnectionCheckClient();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore, checkClient);

        var result = await presenter.CheckReadAsync(new RedisConfigurationInput(
            string.Empty,
            "sample.redis.cache.windows.net:6380,password=connection-secret,ssl=True",
            string.Empty));

        Assert.True(result.Succeeded);
        Assert.True(checkClient.ReadCalled);
        Assert.False(checkClient.WriteCalled);
        Assert.Equal("sample", checkClient.ReadSyncNamespace);
        Assert.Equal(
            "sample.redis.cache.windows.net:6380",
            checkClient.ReadOptions?.Diagnostics.SafeEndpoint);
        Assert.True(checkClient.ReadOptions?.ConfigurationOptions.Ssl);
        Assert.False(checkClient.ReadOptions?.ConfigurationOptions.AllowAdmin);
        Assert.Equal("connection-secret", checkClient.ReadOptions?.ConfigurationOptions.Password);
        Assert.Null(configStore.SavedConfig);
        Assert.Null(secretStore.SavedAccessKey);
    }

    [Fact]
    public async Task CheckWriteAsyncUsesExplicitAccessKeyWithoutSavingConfigOrSecret()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var checkClient = new FakeRedisConnectionCheckClient();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore, checkClient);

        var result = await presenter.CheckWriteAsync(new RedisConfigurationInput(
            "phase1a",
            "sample.redis.cache.windows.net:6380,password=connection-secret,ssl=True",
            "explicit-secret"));

        Assert.True(result.Succeeded);
        Assert.False(checkClient.ReadCalled);
        Assert.True(checkClient.WriteCalled);
        Assert.Equal("phase1a", checkClient.WriteSyncNamespace);
        Assert.Equal(
            "sample.redis.cache.windows.net:6380",
            checkClient.WriteOptions?.Diagnostics.SafeEndpoint);
        Assert.Equal("explicit-secret", checkClient.WriteOptions?.ConfigurationOptions.Password);
        Assert.Null(configStore.SavedConfig);
        Assert.Null(secretStore.SavedAccessKey);
    }

    [Fact]
    public async Task CheckReadAsyncReturnsValidationErrorsBeforeConnecting()
    {
        var configStore = new FakeConfigStore();
        var secretStore = new FakeSecretStore();
        var checkClient = new FakeRedisConnectionCheckClient();
        var presenter = new RedisConfigurationPresenter(configStore, secretStore, checkClient);

        var result = await presenter.CheckReadAsync(new RedisConfigurationInput(
            "phase1a",
            "example.redis.cache.windows.net:6380",
            " "));

        Assert.False(result.Succeeded);
        Assert.Contains("Redis access key is required.", result.Errors);
        Assert.False(checkClient.ReadCalled);
        Assert.False(checkClient.WriteCalled);
        Assert.Null(configStore.SavedConfig);
        Assert.Null(secretStore.SavedAccessKey);
    }

    [Fact]
    public async Task CheckWriteAsyncDoesNotLeakSecretBearingEndpointOrKeyInValidationErrors()
    {
        var secretStore = new FakeSecretStore();
        var checkClient = new FakeRedisConnectionCheckClient();
        var presenter = new RedisConfigurationPresenter(
            new FakeConfigStore(),
            secretStore,
            checkClient);

        var result = await presenter.CheckWriteAsync(new RedisConfigurationInput(
            "phase1a",
            "password=super-secret",
            "stored-access-key"));

        Assert.False(result.Succeeded);
        Assert.All(result.Errors, error =>
        {
            Assert.DoesNotContain("super-secret", error);
            Assert.DoesNotContain("stored-access-key", error);
            Assert.DoesNotContain("password=super-secret", error, StringComparison.OrdinalIgnoreCase);
        });
        Assert.False(checkClient.ReadCalled);
        Assert.False(checkClient.WriteCalled);
        Assert.Null(secretStore.SavedAccessKey);
    }

    private static string CreateConfigPath()
    {
        return Path.Combine(
            AppContext.BaseDirectory,
            "config-ui-tests",
            Guid.NewGuid().ToString("N"),
            JsonAppConfigStore.ConfigFileName);
    }

    private sealed class FakeConfigStore : IAppConfigStore
    {
        public AppConfig? LoadedConfig { get; init; }

        public AppConfig? SavedConfig { get; private set; }

        public ValueTask<AppConfig?> LoadAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(LoadedConfig);

        public ValueTask SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
        {
            SavedConfig = config;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeSecretStore : ISecretStore
    {
        private readonly string? _storedAccessKey;

        public FakeSecretStore(string? storedAccessKey = null)
        {
            _storedAccessKey = storedAccessKey;
        }

        public string? SavedAccessKey { get; private set; }

        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(_storedAccessKey);

        public ValueTask SaveRedisAccessKeyAsync(
            string accessKey,
            CancellationToken cancellationToken = default)
        {
            SavedAccessKey = accessKey;
            return ValueTask.CompletedTask;
        }

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;
    }

    private sealed class FakeRedisConnectionCheckClient : IRedisConnectionCheckClient
    {
        public bool ReadCalled { get; private set; }

        public bool WriteCalled { get; private set; }

        public RedisConnectionOptions? ReadOptions { get; private set; }

        public RedisConnectionOptions? WriteOptions { get; private set; }

        public string? ReadSyncNamespace { get; private set; }

        public string? WriteSyncNamespace { get; private set; }

        public Task<RedisConnectionCheckResult> CheckReadAsync(
            RedisConnectionOptions connectionOptions,
            string syncNamespace,
            CancellationToken cancellationToken = default)
        {
            ReadCalled = true;
            ReadOptions = connectionOptions;
            ReadSyncNamespace = syncNamespace;
            return Task.FromResult(RedisConnectionCheckResult.Successful(
                RedisConnectionCheckKind.Read,
                connectionOptions.Diagnostics.SafeEndpoint));
        }

        public Task<RedisConnectionCheckResult> CheckWriteAsync(
            RedisConnectionOptions connectionOptions,
            string syncNamespace,
            CancellationToken cancellationToken = default)
        {
            WriteCalled = true;
            WriteOptions = connectionOptions;
            WriteSyncNamespace = syncNamespace;
            return Task.FromResult(RedisConnectionCheckResult.Successful(
                RedisConnectionCheckKind.Write,
                connectionOptions.Diagnostics.SafeEndpoint));
        }
    }
}
