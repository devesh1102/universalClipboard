using StackExchange.Redis;
using UniversalClipboard.Status;

namespace UniversalClipboard.Redis;

public sealed record RedisConnectionDiagnostics(string Host, int? Port, bool Ssl, bool AllowAdmin)
{
    public string SafeEndpoint => Port is > 0 ? $"{Host}:{Port.Value}" : Host;

    public override string ToString() => SafeEndpoint;

    internal static RedisConnectionDiagnostics FromConfigurationOptions(
        ConfigurationOptions configurationOptions)
    {
        ArgumentNullException.ThrowIfNull(configurationOptions);

        var endpoint = configurationOptions.EndPoints.FirstOrDefault();
        var safeEndpoint = endpoint is null
            ? null
            : SafeRedisEndpoint.FromEndPoint(endpoint);

        if (safeEndpoint is null)
        {
            throw new RedisConnectionOptionsException(
                RedisConnectionOptionsIssueCode.RedisEndpointInvalid,
                "Redis endpoint could not be parsed into safe diagnostics.");
        }

        return new RedisConnectionDiagnostics(
            safeEndpoint.Host,
            safeEndpoint.Port,
            configurationOptions.Ssl,
            configurationOptions.AllowAdmin);
    }
}
