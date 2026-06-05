namespace UniversalClipboard.Configuration;

public enum AppConfigIssueCode
{
    SyncNamespaceRequired,
    SyncNamespaceInvalid,
    RedisEndpointRequired,
    RedisEndpointInvalid,
    RedisEndpointContainsSecret,
    MaxTextBytesInvalid,
    HistoryLimitInvalid,
    SystemClipboardSyncIntervalInvalid
}

public sealed record AppConfigValidationIssue(AppConfigIssueCode Code, string Message);

public sealed record AppConfigValidationResult(IReadOnlyList<AppConfigValidationIssue> Issues)
{
    public static AppConfigValidationResult Success { get; } = new(Array.Empty<AppConfigValidationIssue>());

    public bool IsValid => Issues.Count == 0;
}
