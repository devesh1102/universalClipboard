namespace UniversalClipboard.Secrets;

public sealed class WindowsSecretStoreOptions
{
    public const string DefaultRedisAccessKeyCredentialTarget = "UniversalClipboard:RedisAccessKey";

    private const string DpapiFallbackFileName = "redis-access-key.dat";

    public WindowsSecretStoreOptions(
        string? credentialTarget = null,
        string? dpapiFallbackFilePath = null)
    {
        CredentialTarget = ValidateCredentialTarget(
            credentialTarget ?? DefaultRedisAccessKeyCredentialTarget);
        DpapiFallbackFilePath = ValidateDpapiFallbackFilePath(
            dpapiFallbackFilePath ?? GetDefaultDpapiFallbackFilePath());
    }

    public string CredentialTarget { get; }

    public string DpapiFallbackFilePath { get; }

    public static WindowsSecretStoreOptions ForSyncNamespace(string syncNamespace)
        => new(CreateRedisAccessKeyCredentialTarget(syncNamespace));

    public static string CreateRedisAccessKeyCredentialTarget(string syncNamespace)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(syncNamespace);

        if (syncNamespace.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException(
                "Sync namespace must not contain whitespace or control characters.",
                nameof(syncNamespace));
        }

        return $"{DefaultRedisAccessKeyCredentialTarget}:{syncNamespace}";
    }

    public static string GetDefaultDpapiFallbackFilePath()
    {
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new InvalidOperationException("The current user local application data directory is unavailable.");
        }

        return Path.Combine(
            localApplicationData,
            ApplicationMetadata.DisplayName,
            "secrets",
            DpapiFallbackFileName);
    }

    private static string ValidateCredentialTarget(string credentialTarget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialTarget);

        if (credentialTarget.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Credential Manager target must not contain control characters.",
                nameof(credentialTarget));
        }

        return credentialTarget;
    }

    private static string ValidateDpapiFallbackFilePath(string dpapiFallbackFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dpapiFallbackFilePath);

        if (!Path.IsPathFullyQualified(dpapiFallbackFilePath))
        {
            throw new ArgumentException(
                "DPAPI fallback path must be fully qualified.",
                nameof(dpapiFallbackFilePath));
        }

        var fullPath = Path.GetFullPath(dpapiFallbackFilePath);
        if (string.IsNullOrWhiteSpace(Path.GetFileName(fullPath)))
        {
            throw new ArgumentException(
                "DPAPI fallback path must include a file name.",
                nameof(dpapiFallbackFilePath));
        }

        var expectedRoot = Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ApplicationMetadata.DisplayName));
        var expectedRootWithSeparator = expectedRoot.EndsWith(Path.DirectorySeparatorChar)
            ? expectedRoot
            : expectedRoot + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(expectedRootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "DPAPI fallback path must be under the current user's UniversalClipboard local app data directory.",
                nameof(dpapiFallbackFilePath));
        }

        if (string.Equals(Path.GetExtension(fullPath), ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "DPAPI fallback path must not be a JSON file.",
                nameof(dpapiFallbackFilePath));
        }

        return fullPath;
    }
}
