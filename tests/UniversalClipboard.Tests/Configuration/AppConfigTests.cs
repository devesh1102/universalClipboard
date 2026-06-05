using UniversalClipboard.Configuration;
using UniversalClipboard.Redis;
using Xunit;

namespace UniversalClipboard.Tests.Configuration;

public sealed class AppConfigTests
{
    [Fact]
    public void DefaultsMatchPhase1ADecisions()
    {
        var config = new AppConfig();

        Assert.Equal(64 * 1024, config.MaxTextBytes);
        Assert.Equal(100, config.HistoryLimit);
        Assert.Equal(20, AppConfigDefaults.HistoryPickerLimit);
        Assert.Equal("Alt+V", config.HistoryHotkey);
        Assert.False(config.UploadEnabled);
        Assert.False(config.SystemClipboardSyncEnabled);
        Assert.Equal(5, config.SystemClipboardSyncIntervalSeconds);
        Assert.Equal(5, AppConfigDefaults.MinSystemClipboardSyncIntervalSeconds);
        Assert.Equal(3600, AppConfigDefaults.MaxSystemClipboardSyncIntervalSeconds);
    }

    [Fact]
    public void ValidateAcceptsConfiguredUpload()
    {
        var config = new AppConfig
        {
            SyncNamespace = "dev",
            RedisEndpoint = "example.redis.cache.windows.net:6380",
            UploadEnabled = true
        };

        Assert.True(config.Validate().IsValid);
    }

    [Fact]
    public void ValidateAcceptsDisabledUploadWithoutRedisEndpoint()
    {
        var config = new AppConfig
        {
            SyncNamespace = "dev",
            UploadEnabled = false
        };

        Assert.True(config.Validate().IsValid);
    }

    [Fact]
    public void ValidateAcceptsInstallerClipboardSyncPreferenceBeforeRedisConfiguration()
    {
        var config = new AppConfig
        {
            SystemClipboardSyncEnabled = true
        };

        Assert.True(config.Validate().IsValid);
    }

    [Fact]
    public void ValidateAcceptsNonSecretRedisConnectionStringOptions()
    {
        var config = new AppConfig
        {
            SyncNamespace = "dev",
            RedisEndpoint = "example.redis.cache.windows.net:6379,ssl=false,allowAdmin=true,abortConnect=false",
            UploadEnabled = true
        };

        Assert.True(config.Validate().IsValid);
    }

    [Fact]
    public void ValidateRejectsUnsafeOrIncompleteUploadConfig()
    {
        var config = new AppConfig
        {
            SyncNamespace = "bad namespace",
            UploadEnabled = true,
            MaxTextBytes = AppConfigDefaults.MaxTextBytes + 1,
            HistoryLimit = 0
        };

        var result = config.Validate();

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.SyncNamespaceInvalid);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.RedisEndpointRequired);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.MaxTextBytesInvalid);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.HistoryLimitInvalid);
    }

    [Theory]
    [InlineData("bad:namespace")]
    [InlineData("bad/namespace")]
    [InlineData("bad{namespace}")]
    public void ValidateRejectsSyncNamespaceUnsafeForRedisKey(string syncNamespace)
    {
        var config = new AppConfig
        {
            SyncNamespace = syncNamespace,
            RedisEndpoint = "example.redis.cache.windows.net:6380",
            UploadEnabled = true
        };

        var result = config.Validate();

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.SyncNamespaceInvalid);
    }

    [Fact]
    public void ValidateRejectsSyncNamespaceLongerThanRedisKeyLimit()
    {
        var config = new AppConfig
        {
            SyncNamespace = new string('a', RedisClipSetKey.MaxSyncNamespaceLength + 1),
            RedisEndpoint = "example.redis.cache.windows.net:6380",
            UploadEnabled = true
        };

        var result = config.Validate();

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.SyncNamespaceInvalid);
    }

    [Fact]
    public void ValidateRejectsSecretMaterialInRedisEndpoint()
    {
        var config = new AppConfig
        {
            SyncNamespace = "dev",
            RedisEndpoint = "example.redis.cache.windows.net:6380,password=super-secret",
            UploadEnabled = true
        };

        var result = config.Validate();

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.RedisEndpointContainsSecret);
    }

    [Fact]
    public void ValidateRejectsInvalidRedisEndpoint()
    {
        var config = new AppConfig
        {
            SyncNamespace = "dev",
            RedisEndpoint = "bad endpoint",
            UploadEnabled = true
        };

        var result = config.Validate();

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Code == AppConfigIssueCode.RedisEndpointInvalid);
    }

    [Fact]
    public void DefaultConfigPathUsesLocalAppData()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.StartsWith(localAppData, JsonAppConfigStore.DefaultConfigPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(
            Path.Combine(JsonAppConfigStore.AppDirectoryName, JsonAppConfigStore.ConfigFileName),
            JsonAppConfigStore.DefaultConfigPath,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoadReturnsNullWhenConfigFileIsMissing()
    {
        var configPath = CreateConfigPath();
        var store = new JsonAppConfigStore(configPath);

        Assert.Null(await store.LoadAsync());
    }

    [Fact]
    public async Task SaveAndLoadRoundTripUsesNonSecretCamelCaseJson()
    {
        var configPath = CreateConfigPath();
        var store = new JsonAppConfigStore(configPath);
        var config = new AppConfig
        {
            SyncNamespace = "dev",
            RedisEndpoint = "example.redis.cache.windows.net:6380",
            MaxTextBytes = 1024,
            HistoryLimit = 10,
            HistoryHotkey = "Ctrl+Shift+V",
            UploadEnabled = true,
            SystemClipboardSyncEnabled = true,
            SystemClipboardSyncIntervalSeconds = 30
        };

        await store.SaveAsync(config);

        var json = await File.ReadAllTextAsync(configPath);
        Assert.Contains("\"syncNamespace\"", json);
        Assert.Contains("\"redisEndpoint\"", json);
        Assert.Contains("\"maxTextBytes\"", json);
        Assert.Contains("\"historyLimit\"", json);
        Assert.Contains("\"historyHotkey\"", json);
        Assert.Contains("\"uploadEnabled\"", json);
        Assert.Contains("\"systemClipboardSyncEnabled\"", json);
        Assert.Contains("\"systemClipboardSyncIntervalSeconds\"", json);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("accessKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(config, await store.LoadAsync());
    }

    [Fact]
    public async Task LoadAppliesDefaultsForMissingOptionalFields()
    {
        var configPath = CreateConfigPath();
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        await File.WriteAllTextAsync(
            configPath,
            """
            {
              "syncNamespace": "dev",
              "redisEndpoint": "example.redis.cache.windows.net:6380",
              "uploadEnabled": true
            }
            """);

        var config = await new JsonAppConfigStore(configPath).LoadAsync();

        Assert.NotNull(config);
        Assert.Equal(AppConfigDefaults.MaxTextBytes, config.MaxTextBytes);
        Assert.Equal(AppConfigDefaults.HistoryLimit, config.HistoryLimit);
        Assert.Equal(AppConfigDefaults.HistoryHotkey, config.HistoryHotkey);
        Assert.Equal(AppConfigDefaults.SystemClipboardSyncEnabled, config.SystemClipboardSyncEnabled);
        Assert.Equal(
            AppConfigDefaults.SystemClipboardSyncIntervalSeconds,
            config.SystemClipboardSyncIntervalSeconds);
    }

    [Fact]
    public async Task SaveAndLoadRoundTripAllowsOnlyInstallerClipboardSyncPreference()
    {
        var configPath = CreateConfigPath();
        var store = new JsonAppConfigStore(configPath);
        var config = new AppConfig
        {
            SystemClipboardSyncEnabled = true
        };

        await store.SaveAsync(config);

        var loadedConfig = await store.LoadAsync();
        Assert.NotNull(loadedConfig);
        Assert.True(loadedConfig.SystemClipboardSyncEnabled);
        Assert.Equal(
            AppConfigDefaults.SystemClipboardSyncIntervalSeconds,
            loadedConfig.SystemClipboardSyncIntervalSeconds);
        Assert.False(loadedConfig.UploadEnabled);
        Assert.Equal(string.Empty, loadedConfig.SyncNamespace);
        Assert.Equal(string.Empty, loadedConfig.RedisEndpoint);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(3601)]
    public void ValidateRejectsSystemClipboardSyncIntervalsOutsideBounds(int intervalSeconds)
    {
        var config = new AppConfig
        {
            SystemClipboardSyncIntervalSeconds = intervalSeconds
        };

        var result = config.Validate();

        Assert.False(result.IsValid);
        Assert.Contains(
            result.Issues,
            issue => issue.Code == AppConfigIssueCode.SystemClipboardSyncIntervalInvalid);
    }

    [Fact]
    public async Task LoadDoesNotRejectHandEditedInvalidHistoryHotkey()
    {
        var configPath = CreateConfigPath();
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        await File.WriteAllTextAsync(
            configPath,
            """
            {
              "syncNamespace": "dev",
              "redisEndpoint": "example.redis.cache.windows.net:6380",
              "historyHotkey": "V",
              "uploadEnabled": true
            }
            """);

        var config = await new JsonAppConfigStore(configPath).LoadAsync();

        Assert.NotNull(config);
        Assert.Equal("V", config.HistoryHotkey);
        Assert.True(config.Validate().IsValid);
    }

    [Fact]
    public async Task LoadThrowsForInvalidJson()
    {
        var configPath = CreateConfigPath();
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        await File.WriteAllTextAsync(configPath, "{ invalid json");

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await new JsonAppConfigStore(configPath).LoadAsync());
    }

    [Fact]
    public async Task SaveThrowsForInvalidConfig()
    {
        var configPath = CreateConfigPath();
        var store = new JsonAppConfigStore(configPath);

        await Assert.ThrowsAsync<AppConfigValidationException>(async () =>
            await store.SaveAsync(new AppConfig { UploadEnabled = true }));
    }

    private static string CreateConfigPath()
    {
        return Path.Combine(
            AppContext.BaseDirectory,
            "config-tests",
            Guid.NewGuid().ToString("N"),
            JsonAppConfigStore.ConfigFileName);
    }
}
