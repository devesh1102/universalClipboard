using System.Security.Cryptography;
using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using StackExchange.Redis;
using UniversalClipboard.Configuration;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;

namespace UniversalClipboard.Images;

public sealed class ImageClipService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ImageSyncSettingsStore _settingsStore;
    private readonly ISecretStore _blobSecretStore;
    private readonly IAppConfigStore _configStore;
    private readonly RedisConnectionOptionsFactory _redisOptionsFactory;

    public ImageClipService(
        ImageSyncSettingsStore settingsStore,
        ISecretStore blobSecretStore,
        IAppConfigStore configStore,
        RedisConnectionOptionsFactory redisOptionsFactory)
    {
        _settingsStore = settingsStore;
        _blobSecretStore = blobSecretStore;
        _configStore = configStore;
        _redisOptionsFactory = redisOptionsFactory;
    }

    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
        => (await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false)).Enabled;

    public async Task UploadAsync(
        byte[] bytes,
        string fileName,
        string contentType,
        bool isFile,
        CancellationToken cancellationToken = default)
    {
        var settings = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (!settings.Enabled)
        {
            return;
        }

        if (bytes.Length == 0 || bytes.Length > settings.MaxImageBytes ||
            !ImageClip.IsSafeImageName(fileName, contentType))
        {
            throw new InvalidDataException("Image exceeds configured limits or has an unsupported filename.");
        }

        var (width, height) = ValidateImage(bytes, contentType);
        var (config, options, container) = await ConnectAsync(settings, cancellationToken).ConfigureAwait(false);
        if (!config.UploadEnabled)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid().ToString("N");
        var clip = new ImageClip
        {
            Id = id,
            Namespace = config.SyncNamespace,
            CreatedUtc = now,
            ExpiresUtc = now.AddDays(settings.RetentionDays),
            BlobName = $"images/{config.SyncNamespace}/{id}",
            FileName = fileName,
            ContentType = contentType,
            ByteLength = bytes.Length,
            Width = width,
            Height = height,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            IsFile = isFile
        };

        await container.GetBlobClient(clip.BlobName).UploadAsync(
            BinaryData.FromBytes(bytes),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } },
            cancellationToken).ConfigureAwait(false);

        using var connection = await ConnectionMultiplexer.ConnectAsync(options.ConfigurationOptions).ConfigureAwait(false);
        var database = connection.GetDatabase();
        var key = ImageIndexKey(config.SyncNamespace);
        var json = JsonSerializer.Serialize(clip, JsonOptions);
        const string publishScript = """
            redis.call('ZADD', KEYS[1], ARGV[1], ARGV[2])
            local stop = -(tonumber(ARGV[3]) + 1)
            local removed = redis.call('ZRANGE', KEYS[1], 0, stop)
            redis.call('ZREMRANGEBYRANK', KEYS[1], 0, stop)
            return removed
            """;
        var removed = (RedisResult[]?)await database.ScriptEvaluateAsync(
            publishScript,
            [(RedisKey)key],
            [(RedisValue)now.ToUnixTimeMilliseconds(), (RedisValue)json, (RedisValue)settings.HistoryLimit])
            .ConfigureAwait(false);
        foreach (var member in removed ?? [])
        {
            try
            {
                var oldClip = JsonSerializer.Deserialize<ImageClip>(member.ToString(), JsonOptions);
                if (oldClip is not null && oldClip.IsValid(config.SyncNamespace, DateTimeOffset.MinValue))
                {
                    await container.GetBlobClient(oldClip.BlobName)
                        .DeleteIfExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // The container lifecycle policy is the fallback for failed cleanup.
            }
        }
    }

    public async Task<IReadOnlyList<ImageClip>> ReadRecentAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (!settings.Enabled)
        {
            return [];
        }

        var (config, options, container) = await ConnectAsync(settings, cancellationToken).ConfigureAwait(false);
        using var connection = await ConnectionMultiplexer.ConnectAsync(options.ConfigurationOptions).ConfigureAwait(false);
        var database = connection.GetDatabase();
        var key = ImageIndexKey(config.SyncNamespace);
        var members = await database
            .SortedSetRangeByRankAsync(key, 0, settings.HistoryLimit - 1, Order.Descending)
            .ConfigureAwait(false);
        var result = new List<ImageClip>(members.Length);
        foreach (var member in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var clip = JsonSerializer.Deserialize<ImageClip>(member.ToString(), JsonOptions);
                if (clip is not null && clip.IsValid(config.SyncNamespace, DateTimeOffset.UtcNow))
                {
                    result.Add(clip);
                }
                else if (clip is not null
                    && clip.IsValid(config.SyncNamespace, DateTimeOffset.MinValue)
                    && clip.ExpiresUtc <= DateTimeOffset.UtcNow
                    && await database.SortedSetRemoveAsync(key, member).ConfigureAwait(false))
                {
                    try
                    {
                        await container.GetBlobClient(clip.BlobName)
                            .DeleteIfExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // The container lifecycle policy is the fallback for failed cleanup.
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        return result;
    }

    public async Task<byte[]> DownloadAsync(ImageClip clip, CancellationToken cancellationToken = default)
    {
        var settings = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        var (config, _, container) = await ConnectAsync(settings, cancellationToken).ConfigureAwait(false);
        if (!settings.Enabled || !clip.IsValid(config.SyncNamespace, DateTimeOffset.UtcNow)
            || clip.ByteLength > settings.MaxImageBytes)
        {
            throw new InvalidDataException("Image is unavailable or exceeds configured limits.");
        }

        var blob = container.GetBlobClient(clip.BlobName);
        var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (properties.Value.ContentLength != clip.ByteLength)
        {
            throw new InvalidDataException("Image length does not match its history record.");
        }

        var response = await blob.DownloadStreamingAsync(
            new BlobDownloadOptions
            {
                Conditions = new BlobRequestConditions { IfMatch = properties.Value.ETag }
            },
            cancellationToken).ConfigureAwait(false);
        await using var source = response.Value.Content;
        await using var destination = new MemoryStream((int)clip.ByteLength);
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (destination.Length + read > clip.ByteLength)
            {
                throw new InvalidDataException("Image exceeds its recorded length.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        var bytes = destination.ToArray();
        if (bytes.LongLength != clip.ByteLength ||
            !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), clip.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Image data does not match its history record.");
        }

        var (width, height) = ValidateImage(bytes, clip.ContentType);
        if (width != clip.Width || height != clip.Height)
        {
            throw new InvalidDataException("Image dimensions do not match its history record.");
        }
        return bytes;
    }

    internal static (int Width, int Height) ValidateImage(byte[] bytes, string contentType)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
        var expectedFormat = contentType == "image/png"
            ? System.Drawing.Imaging.ImageFormat.Png.Guid
            : System.Drawing.Imaging.ImageFormat.Jpeg.Guid;
        if (image.RawFormat.Guid != expectedFormat || image.Width <= 0 || image.Height <= 0
            || (long)image.Width * image.Height > 32_000_000)
        {
            throw new InvalidDataException("Unsupported or oversized image.");
        }

        return (image.Width, image.Height);
    }

    public static string ImageIndexKey(string syncNamespace) => $"uc:{syncNamespace}:image-clips";

    internal static BlobContainerClient CreateContainerClient(string credential, string? containerName)
    {
        if (string.IsNullOrWhiteSpace(credential))
        {
            throw new InvalidDataException("Blob Storage credentials are required.");
        }

        try
        {
            BlobContainerClient container;
            if (Uri.TryCreate(credential, UriKind.Absolute, out var uri))
            {
                if (uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Query)
                    || !string.IsNullOrEmpty(uri.UserInfo))
                {
                    throw new InvalidDataException("An HTTPS container SAS URL is required.");
                }
                container = new BlobContainerClient(uri);
            }
            else
            {
                if (!ImageSyncSettings.IsValidContainerName(containerName))
                {
                    throw new InvalidDataException("A valid Blob container name is required.");
                }
                container = new BlobContainerClient(credential, containerName);
            }

            if (container.Uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(container.Uri.UserInfo))
            {
                throw new InvalidDataException("Blob Storage must use HTTPS.");
            }

            return container;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid Blob Storage connection details.");
        }
    }

    private async Task<(AppConfig Config, RedisConnectionOptions Options, BlobContainerClient Container)> ConnectAsync(
        ImageSyncSettings settings,
        CancellationToken cancellationToken)
    {
        var config = await _configStore.LoadAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Redis is not configured.");
        var options = await _redisOptionsFactory.CreateAsync(config, cancellationToken).ConfigureAwait(false);
        var credential = await _blobSecretStore.GetRedisAccessKeyAsync(cancellationToken).ConfigureAwait(false);
        return (config, options, CreateContainerClient(credential ?? string.Empty, settings.ContainerName));
    }
}
