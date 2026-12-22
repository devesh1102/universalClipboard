using System.Text.Json;
using UniversalClipboard.Configuration;
using UniversalClipboard.Secrets;

namespace UniversalClipboard.Images;

public sealed record ImageSyncSettings
{
    public bool Enabled { get; init; }

    public string ContainerName { get; init; } = string.Empty;

    public int HistoryLimit { get; init; } = 5;

    public int MaxImageBytes { get; init; } = 10 * 1024 * 1024;

    public int RetentionDays { get; init; } = 30;

    public void Validate()
    {
        if (HistoryLimit is < 1 or > 100 ||
            MaxImageBytes is < 1 or > 50 * 1024 * 1024 ||
            RetentionDays is < 1 or > 365 ||
            (!string.IsNullOrEmpty(ContainerName) && !IsValidContainerName(ContainerName)))
        {
            throw new InvalidDataException("Image sync settings are outside the allowed limits.");
        }
    }

    public static bool IsValidContainerName(string? name)
    {
        if (name is null || name.Length is < 3 or > 63
            || !char.IsAsciiLetterOrDigit(name[0])
            || !char.IsAsciiLetterOrDigit(name[^1]))
        {
            return false;
        }

        var previousHyphen = false;
        foreach (var character in name)
        {
            if (character == '-')
            {
                if (previousHyphen)
                {
                    return false;
                }
                previousHyphen = true;
            }
            else if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                previousHyphen = false;
            }
            else
            {
                return false;
            }
        }

        return true;
    }
}

public sealed class ImageSyncSettingsStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _path;

    public ImageSyncSettingsStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Path.GetDirectoryName(JsonAppConfigStore.DefaultConfigPath)!,
            "image-sync.json");
    }

    public async Task<ImageSyncSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path))
        {
            return new ImageSyncSettings();
        }

        await using var stream = File.OpenRead(_path);
        var settings = await JsonSerializer.DeserializeAsync<ImageSyncSettings>(stream, Options, cancellationToken)
            ?? throw new InvalidDataException("Image sync settings are empty.");
        settings.Validate();
        return settings;
    }

    public async Task SaveAsync(ImageSyncSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
            {
                await JsonSerializer.SerializeAsync(stream, settings, Options, cancellationToken);
            }

            File.Move(temporaryPath, _path, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    public static ISecretStore CreateSecretStore()
    {
        var root = Path.GetDirectoryName(JsonAppConfigStore.DefaultConfigPath)!;
        return new WindowsSecretStore(new WindowsSecretStoreOptions(
            "UniversalClipboard:ImageBlobContainer",
            Path.Combine(root, "secrets", "image-blob-container.dat")));
    }
}
