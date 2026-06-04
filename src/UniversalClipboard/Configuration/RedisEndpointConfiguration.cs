using StackExchange.Redis;
using UniversalClipboard.Status;

namespace UniversalClipboard.Configuration;

internal static class RedisEndpointConfiguration
{
    private static readonly string[] SecretOrAuthOptionNames =
    [
        "password",
        "passwd",
        "accesskey",
        "access_key",
        "primarykey",
        "primary_key",
        "secondarykey",
        "secondary_key",
        "key",
        "user",
        "username"
    ];

    public static bool ContainsSecretMaterial(string? redisEndpoint)
    {
        if (string.IsNullOrWhiteSpace(redisEndpoint))
        {
            return false;
        }

        if (redisEndpoint.Contains('@', StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var option in redisEndpoint.Split([',', ';'], StringSplitOptions.TrimEntries))
        {
            var equalsIndex = option.IndexOf('=', StringComparison.Ordinal);
            if (equalsIndex <= 0)
            {
                continue;
            }

            var optionName = option[..equalsIndex].Trim();
            if (SecretOrAuthOptionNames.Contains(optionName, StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var secretName in SecretOrAuthOptionNames)
        {
            if (redisEndpoint.Contains($"{secretName}=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return redisEndpoint.Contains("://", StringComparison.Ordinal)
            && Uri.TryCreate(redisEndpoint, UriKind.Absolute, out var uri)
            && !string.IsNullOrWhiteSpace(uri.UserInfo);
    }

    public static bool TryParseNonSecret(
        string? redisEndpoint,
        out ConfigurationOptions? configurationOptions)
    {
        configurationOptions = null;

        if (string.IsNullOrWhiteSpace(redisEndpoint)
            || ContainsSecretMaterial(redisEndpoint)
            || redisEndpoint.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return false;
        }

        if (!TryNormalizeForStackExchangeRedis(redisEndpoint, out var normalizedEndpoint))
        {
            return false;
        }

        try
        {
            configurationOptions = ConfigurationOptions.Parse(normalizedEndpoint);
        }
        catch
        {
            configurationOptions = null;
            return false;
        }

        if (configurationOptions.EndPoints.Count == 0)
        {
            configurationOptions = null;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(configurationOptions.Password)
            || !string.IsNullOrWhiteSpace(ReadParsedUser(configurationOptions)))
        {
            configurationOptions = null;
            return false;
        }

        return true;
    }

    public static bool TryParseConnectionString(
        string? connectionString,
        out RedisConnectionStringParts? parts)
    {
        parts = null;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        var trimmed = connectionString.Trim();
        if (TryParseRedisUri(trimmed, out parts))
        {
            return true;
        }

        try
        {
            var configurationOptions = ConfigurationOptions.Parse(trimmed);
            var safeEndpoint = configurationOptions.EndPoints
                .Select(SafeRedisEndpoint.FromEndPoint)
                .FirstOrDefault(static endpoint => endpoint is not null);
            if (safeEndpoint is null)
            {
                return false;
            }

            parts = new RedisConnectionStringParts(
                safeEndpoint.SafeEndpoint,
                configurationOptions.Password ?? string.Empty);
            return true;
        }
        catch
        {
            parts = null;
            return false;
        }
    }

    public static string DeriveNamespaceFromEndpoint(string? redisEndpoint)
    {
        var safeEndpoint = SafeRedisEndpoint.FromEndpoint(redisEndpoint);
        var host = safeEndpoint?.Host;
        if (string.IsNullOrWhiteSpace(host))
        {
            return string.Empty;
        }

        var firstLabel = host.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstLabel))
        {
            return string.Empty;
        }

        var normalized = new string(firstLabel
            .Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-')
            .ToArray())
            .Trim('-');

        return string.IsNullOrWhiteSpace(normalized)
            ? string.Empty
            : normalized[..Math.Min(normalized.Length, UniversalClipboard.Redis.RedisClipSetKey.MaxSyncNamespaceLength)];
    }

    private static bool TryNormalizeForStackExchangeRedis(string redisEndpoint, out string normalizedEndpoint)
    {
        normalizedEndpoint = redisEndpoint.Trim();

        if (!redisEndpoint.Contains("://", StringComparison.Ordinal))
        {
            return true;
        }

        if (!Uri.TryCreate(redisEndpoint, UriKind.Absolute, out var uri)
            || (!uri.Scheme.Equals("redis", StringComparison.OrdinalIgnoreCase)
                && !uri.Scheme.Equals("rediss", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(uri.Host)
            || uri.Port is < -1 or 0 or > 65535
            || !string.IsNullOrWhiteSpace(uri.UserInfo)
            || !string.IsNullOrWhiteSpace(uri.Query)
            || !string.IsNullOrWhiteSpace(uri.Fragment)
            || (uri.AbsolutePath.Length > 0 && uri.AbsolutePath != "/"))
        {
            normalizedEndpoint = string.Empty;
            return false;
        }

        normalizedEndpoint = uri.Port > 0
            ? $"{uri.Host}:{uri.Port}"
            : uri.Host;
        return true;
    }

    private static bool TryParseRedisUri(
        string connectionString,
        out RedisConnectionStringParts? parts)
    {
        parts = null;
        if (!connectionString.Contains("://", StringComparison.Ordinal)
            || !Uri.TryCreate(connectionString, UriKind.Absolute, out var uri)
            || (!uri.Scheme.Equals("redis", StringComparison.OrdinalIgnoreCase)
                && !uri.Scheme.Equals("rediss", StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrWhiteSpace(uri.Host)
            || uri.Port is < -1 or 0 or > 65535)
        {
            return false;
        }

        var endpoint = uri.Port > 0
            ? $"{uri.Host}:{uri.Port}"
            : uri.Host;
        var accessKey = string.Empty;
        if (!string.IsNullOrWhiteSpace(uri.UserInfo))
        {
            var userInfo = Uri.UnescapeDataString(uri.UserInfo);
            var separatorIndex = userInfo.IndexOf(':', StringComparison.Ordinal);
            accessKey = separatorIndex >= 0
                ? userInfo[(separatorIndex + 1)..]
                : userInfo;
        }

        parts = new RedisConnectionStringParts(endpoint, accessKey);
        return true;
    }

    private static string? ReadParsedUser(ConfigurationOptions configurationOptions)
    {
        var userProperty = typeof(ConfigurationOptions).GetProperty("User");
        return userProperty?.GetValue(configurationOptions) as string;
    }
}

internal sealed record RedisConnectionStringParts(string RedisEndpoint, string RedisAccessKey);
