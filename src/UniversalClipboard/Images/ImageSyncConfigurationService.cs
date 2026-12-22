using Azure;
using Azure.Storage.Blobs;
using UniversalClipboard.Secrets;

namespace UniversalClipboard.Images;

internal sealed class ImageSyncConfigurationService(
    ImageSyncSettingsStore settingsStore,
    ISecretStore secretStore,
    Func<BlobContainerClient, CancellationToken, Task>? createContainer = null)
{
    public const string DefaultContainerName = "universalclipboard-images";

    public async Task SaveAsync(
        ImageSyncSettings settings,
        string? newCredential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var input = newCredential?.Trim();
        if (!settings.Enabled && string.IsNullOrEmpty(input))
        {
            await settingsStore.SaveAsync(settings, cancellationToken);
            return;
        }

        var existing = await secretStore.GetRedisAccessKeyAsync(cancellationToken);
        var credential = string.IsNullOrEmpty(input) ? existing : input;
        if (string.IsNullOrEmpty(credential))
        {
            throw new InvalidDataException("Blob Storage credentials are required.");
        }

        var isSasUrl = Uri.TryCreate(credential, UriKind.Absolute, out _);
        if (!isSasUrl && string.IsNullOrEmpty(settings.ContainerName))
        {
            settings = settings with { ContainerName = DefaultContainerName };
        }

        var container = ImageClipService.CreateContainerClient(credential, settings.ContainerName);
        if (settings.Enabled && !isSasUrl && settings.ContainerName == DefaultContainerName)
        {
            try
            {
                if (createContainer is null)
                {
                    await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
                }
                else
                {
                    await createContainer(container, cancellationToken);
                }
            }
            catch (RequestFailedException)
            {
                throw new ImageContainerProvisionException();
            }
        }

        if (!string.IsNullOrEmpty(input))
        {
            await secretStore.SaveRedisAccessKeyAsync(input, cancellationToken);
        }

        try
        {
            await settingsStore.SaveAsync(settings, cancellationToken);
        }
        catch
        {
            if (!string.IsNullOrEmpty(input))
            {
                try
                {
                    if (string.IsNullOrEmpty(existing))
                    {
                        await secretStore.DeleteRedisAccessKeyAsync(CancellationToken.None);
                    }
                    else
                    {
                        await secretStore.SaveRedisAccessKeyAsync(existing, CancellationToken.None);
                    }
                }
                catch
                {
                }
            }
            throw;
        }
    }
}

internal sealed class ImageContainerProvisionException : Exception;
