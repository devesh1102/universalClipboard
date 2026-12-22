using System.Security.Cryptography;
using UniversalClipboard.Configuration;
using UniversalClipboard.Images;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using Xunit;

namespace UniversalClipboard.Tests.Images;

public sealed class ImageClipTests
{
    [Fact]
    public void StorageConnectionStringCreatesHttpsContainerClient()
    {
        var key = Convert.ToBase64String(new byte[32]);
        var connectionString = $"DefaultEndpointsProtocol=https;AccountName=exampleaccount;AccountKey={key};EndpointSuffix=core.windows.net";
        var client = ImageClipService.CreateContainerClient(connectionString, "clip-images");

        Assert.Equal("https", client.Uri.Scheme);
        Assert.Equal("exampleaccount.blob.core.windows.net", client.Uri.Host);
        Assert.Equal("/clip-images", client.Uri.AbsolutePath);
        Assert.DoesNotContain(key, client.Uri.ToString());
    }

    [Fact]
    public void StorageRejectsInvalidOrInsecureConnectionDetailsWithoutLeakingThem()
    {
        var key = Convert.ToBase64String(new byte[32]);
        var connectionString = $"DefaultEndpointsProtocol=http;AccountName=exampleaccount;AccountKey={key};EndpointSuffix=core.windows.net";
        var error = Assert.Throws<InvalidDataException>(() =>
            ImageClipService.CreateContainerClient(connectionString, "clip-images"));
        Assert.DoesNotContain(key, error.ToString());
        Assert.Throws<InvalidDataException>(() =>
            ImageClipService.CreateContainerClient(connectionString, ""));
        Assert.Throws<InvalidDataException>(() =>
            ImageClipService.CreateContainerClient("not a connection string", "clip-images"));
        Assert.False(ImageSyncSettings.IsValidContainerName("Bad--Name"));
    }

    [Fact]
    public void ExistingHttpsContainerSasRemainsSupportedWithoutAContainerName()
    {
        const string sasUrl = "https://exampleaccount.blob.core.windows.net/clip-images?sv=2023-11-03&sig=example";
        var client = ImageClipService.CreateContainerClient(sasUrl, null);
        Assert.Equal("/clip-images", client.Uri.AbsolutePath);
        Assert.Throws<InvalidDataException>(() =>
            ImageClipService.CreateContainerClient("http://example.test/clip-images?sig=example", null));
    }

    [Fact]
    public async Task ConfigurationStoresConnectionStringOnlyInSecretStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "image-sync.json");
            var secrets = new MemorySecretStore();
            var store = new ImageSyncSettingsStore(path);
            var service = new ImageSyncConfigurationService(store, secrets);
            var connectionString = ExampleConnectionString();
            await service.SaveAsync(new ImageSyncSettings
            {
                Enabled = true,
                ContainerName = "clip-images"
            }, connectionString);

            Assert.Equal(connectionString, secrets.Value);
            Assert.Equal("clip-images", (await store.LoadAsync()).ContainerName);
            Assert.DoesNotContain(connectionString, await File.ReadAllTextAsync(path));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task BlankContainerNameCreatesAndSavesDefaultContainer()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ImageSyncSettingsStore(Path.Combine(root, "image-sync.json"));
            var secrets = new MemorySecretStore();
            string? createdContainer = null;
            var service = new ImageSyncConfigurationService(store, secrets, (container, _) =>
            {
                createdContainer = container.Name;
                return Task.CompletedTask;
            });

            await service.SaveAsync(new ImageSyncSettings { Enabled = true }, ExampleConnectionString());

            Assert.Equal(ImageSyncConfigurationService.DefaultContainerName, createdContainer);
            Assert.Equal(createdContainer, (await store.LoadAsync()).ContainerName);
            Assert.Equal(ExampleConnectionString(), secrets.Value);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task FailedDefaultContainerCreationDoesNotSaveSettingsOrCredential()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(root, "image-sync.json");
            var secrets = new MemorySecretStore();
            var service = new ImageSyncConfigurationService(new ImageSyncSettingsStore(path), secrets,
                (_, _) => throw new Azure.RequestFailedException(403, "storage rejected request"));

            await Assert.ThrowsAsync<ImageContainerProvisionException>(() =>
                service.SaveAsync(new ImageSyncSettings { Enabled = true }, ExampleConnectionString()));

            Assert.Null(secrets.Value);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task ConfigurationKeepsExistingSasAndRestoresCredentialWhenSavingSettingsFails()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        const string existing = "https://exampleaccount.blob.core.windows.net/clip-images?sv=2023-11-03&sig=example";
        try
        {
            var secrets = new MemorySecretStore { Value = existing };
            var goodStore = new ImageSyncSettingsStore(Path.Combine(root, "settings.json"));
            await new ImageSyncConfigurationService(goodStore, secrets)
                .SaveAsync(new ImageSyncSettings { Enabled = true }, "");
            Assert.Equal(existing, secrets.Value);

            var blockedPath = Path.Combine(root, "blocked");
            Directory.CreateDirectory(blockedPath);
            var broken = new ImageSyncConfigurationService(new ImageSyncSettingsStore(blockedPath), secrets);
            var error = await Assert.ThrowsAnyAsync<Exception>(() =>
                broken.SaveAsync(new ImageSyncSettings { Enabled = true, ContainerName = "clip-images" }, ExampleConnectionString()));
            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal(existing, secrets.Value);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task DisabledImageSyncDoesNotAccessRedisOrBlobCredentials()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        var secret = new UnavailableSecretStore();
        var service = new ImageClipService(
            new ImageSyncSettingsStore(Path.Combine(root, "image-sync.json")),
            secret,
            new UnavailableConfigStore(),
            new RedisConnectionOptionsFactory(secret));

        Assert.Empty(await service.ReadRecentAsync());
        await service.UploadAsync([], "invalid", "invalid", false);
    }

    [Fact]
    public void ImageValidationChecksEncodedFormatAndDimensions()
    {
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        Assert.Equal((1, 1), ImageClipService.ValidateImage(png, "image/png"));
        Assert.Throws<InvalidDataException>(() => ImageClipService.ValidateImage(png, "image/jpeg"));
    }

    [Fact]
    public void ValidImageMetadataRejectsWrongNamespaceExpiredAndUnsafeNames()
    {
        var now = DateTimeOffset.UtcNow;
        var clip = CreateClip([1, 2, 3], now);
        Assert.True(clip.IsValid("dev", now));
        Assert.False(clip.IsValid("other", now));
        Assert.False(clip.IsValid("dev", now.AddDays(31)));
        Assert.False((clip with { FileName = @"..\sample.png" }).IsValid("dev", now));
        Assert.False((clip with { BlobName = "images/dev/other" }).IsValid("dev", now));
        Assert.False((clip with { Width = 400_000 }).IsValid("dev", now));
        Assert.False((clip with { Sha256 = null! }).IsValid("dev", now));
    }

    [Fact]
    public async Task CacheStoresOriginalBytesAndRejectsTampering()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bytes = new byte[] { 1, 2, 3 };
            var clip = CreateClip(bytes, DateTimeOffset.UtcNow);
            var cache = new ImageFileCache(root);
            var path = await cache.StoreAsync(clip, bytes, CancellationToken.None);
            Assert.Equal("sample.png", Path.GetFileName(path));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                cache.StoreAsync(clip, [4, 5, 6], CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task SettingsDefaultToDisabledAndRoundTripSeparately()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ImageSyncSettingsStore(Path.Combine(root, "image-sync.json"));
            Assert.False((await store.LoadAsync()).Enabled);
            await store.SaveAsync(new ImageSyncSettings { Enabled = true, HistoryLimit = 3, ContainerName = "clip-images" });
            var loaded = await store.LoadAsync();
            Assert.True(loaded.Enabled);
            Assert.Equal(3, loaded.HistoryLimit);
            Assert.Equal("clip-images", loaded.ContainerName);
            Assert.Throws<InvalidDataException>(() => (loaded with { HistoryLimit = 0 }).Validate());
            Assert.Throws<InvalidDataException>(() => (loaded with { ContainerName = "Bad--Name" }).Validate());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task CacheCleanupRemovesOnlyExpiredOwnedEntries()
    {
        var root = Path.Combine(Path.GetTempPath(), "UniversalClipboard-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var now = DateTimeOffset.UtcNow;
            var cache = new ImageFileCache(root);
            var oldPath = await cache.StoreAsync(CreateClip([1], now), [1], CancellationToken.None);
            var freshPath = await cache.StoreAsync(CreateClip([2], now), [2], CancellationToken.None);
            Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(oldPath)!, now.UtcDateTime.AddDays(-8));
            cache.DeleteExpired(now);
            Assert.False(File.Exists(oldPath));
            Assert.True(File.Exists(freshPath));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private static ImageClip CreateClip(byte[] bytes, DateTimeOffset now)
    {
        var id = Guid.NewGuid().ToString("N");
        return new ImageClip
        {
            Id = id,
            Namespace = "dev",
            CreatedUtc = now,
            ExpiresUtc = now.AddDays(30),
            BlobName = $"images/dev/{id}",
            FileName = "sample.png",
            ContentType = "image/png",
            ByteLength = bytes.Length,
            Width = 100,
            Height = 100,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            IsFile = true
        };
    }

    private static string ExampleConnectionString()
        => $"DefaultEndpointsProtocol=https;AccountName=exampleaccount;AccountKey={Convert.ToBase64String(new byte[32])};EndpointSuffix=core.windows.net";

    private sealed class MemorySecretStore : ISecretStore
    {
        public string? Value { get; set; }

        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Value);

        public ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default)
        {
            Value = accessKey;
            return ValueTask.CompletedTask;
        }

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
        {
            Value = null;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class UnavailableConfigStore : IAppConfigStore
    {
        public ValueTask<AppConfig?> LoadAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Configuration should not be read.");

        public ValueTask SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Configuration should not be written.");
    }

    private sealed class UnavailableSecretStore : ISecretStore
    {
        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Secrets should not be read.");

        public ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Secrets should not be written.");

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Secrets should not be deleted.");
    }
}
