using UniversalClipboard.Redis;

namespace UniversalClipboard.Configuration;

public sealed record AppConfig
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

    public AppConfigValidationResult Validate()
    {
        var issues = new List<AppConfigValidationIssue>();
        var hasSyncNamespace = !string.IsNullOrWhiteSpace(SyncNamespace);
        var hasRedisEndpoint = !string.IsNullOrWhiteSpace(RedisEndpoint);

        if ((UploadEnabled || hasRedisEndpoint) && !hasSyncNamespace)
        {
            issues.Add(new AppConfigValidationIssue(
                AppConfigIssueCode.SyncNamespaceRequired,
                "Sync namespace is required."));
        }
        else if (hasSyncNamespace && !RedisClipSetKey.IsValidNamespace(SyncNamespace))
        {
            issues.Add(new AppConfigValidationIssue(
                AppConfigIssueCode.SyncNamespaceInvalid,
                "Sync namespace must be 1-128 characters and contain only letters, digits, '.', '_' or '-'."));
        }

        if (UploadEnabled && !hasRedisEndpoint)
        {
            issues.Add(new AppConfigValidationIssue(
                AppConfigIssueCode.RedisEndpointRequired,
                "Redis endpoint is required before uploads can be enabled."));
        }
        else if (hasRedisEndpoint)
        {
            var containsSecretMaterial = RedisEndpointConfiguration.ContainsSecretMaterial(RedisEndpoint);
            if (containsSecretMaterial)
            {
                issues.Add(new AppConfigValidationIssue(
                    AppConfigIssueCode.RedisEndpointContainsSecret,
                    "Redis endpoint must not contain access keys, passwords, user names, or user info."));
            }

            if (!containsSecretMaterial
                && !RedisEndpointConfiguration.TryParseNonSecret(RedisEndpoint, out _))
            {
                issues.Add(new AppConfigValidationIssue(
                    AppConfigIssueCode.RedisEndpointInvalid,
                    "Redis endpoint must be a host name, optional port, or non-secret Redis connection string."));
            }
        }

        if (MaxTextBytes is <= 0 or > AppConfigDefaults.MaxTextBytes)
        {
            issues.Add(new AppConfigValidationIssue(
                AppConfigIssueCode.MaxTextBytesInvalid,
                $"Max text bytes must be between 1 and {AppConfigDefaults.MaxTextBytes}."));
        }

        if (HistoryLimit is <= 0 or > AppConfigDefaults.HistoryLimit)
        {
            issues.Add(new AppConfigValidationIssue(
                AppConfigIssueCode.HistoryLimitInvalid,
                $"History limit must be between 1 and {AppConfigDefaults.HistoryLimit}."));
        }

        if (SystemClipboardSyncIntervalSeconds is < AppConfigDefaults.MinSystemClipboardSyncIntervalSeconds
            or > AppConfigDefaults.MaxSystemClipboardSyncIntervalSeconds)
        {
            issues.Add(new AppConfigValidationIssue(
                AppConfigIssueCode.SystemClipboardSyncIntervalInvalid,
                $"Windows clipboard sync interval must be between {AppConfigDefaults.MinSystemClipboardSyncIntervalSeconds} and {AppConfigDefaults.MaxSystemClipboardSyncIntervalSeconds} seconds."));
        }

        return issues.Count == 0
            ? AppConfigValidationResult.Success
            : new AppConfigValidationResult(issues.AsReadOnly());
    }
}
