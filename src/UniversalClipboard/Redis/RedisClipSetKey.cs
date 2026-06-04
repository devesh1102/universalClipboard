namespace UniversalClipboard.Redis;

public static class RedisClipSetKey
{
    public const int MaxSyncNamespaceLength = 128;

    public static string ForNamespace(string syncNamespace)
    {
        if (!IsValidNamespace(syncNamespace))
        {
            throw new ArgumentException(
                "Sync namespace must be 1-128 characters and contain only letters, digits, '.', '_' or '-'.",
                nameof(syncNamespace));
        }

        return $"uc:{syncNamespace}:clips";
    }

    public static bool IsValidNamespace(string? syncNamespace)
    {
        if (string.IsNullOrWhiteSpace(syncNamespace) ||
            syncNamespace.Length > MaxSyncNamespaceLength)
        {
            return false;
        }

        return syncNamespace.All(IsAllowedNamespaceCharacter);
    }

    private static bool IsAllowedNamespaceCharacter(char value) =>
        value is >= 'a' and <= 'z'
            or >= 'A' and <= 'Z'
            or >= '0' and <= '9'
            or '.'
            or '_'
            or '-';
}
