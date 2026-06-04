using System.Net;

namespace UniversalClipboard.Status;

public sealed record SafeRedisEndpointInfo(string Host, int? Port)
{
    public string SafeEndpoint => Port is > 0 ? $"{Host}:{Port.Value}" : Host;

    public override string ToString() => SafeEndpoint;
}

public static class SafeRedisEndpoint
{
    public static string? HostFromEndpoint(string? endpoint)
        => FromEndpoint(endpoint)?.Host;

    public static string? DisplayFromEndpoint(string? endpoint)
        => FromEndpoint(endpoint)?.SafeEndpoint;

    public static SafeRedisEndpointInfo? FromEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return null;
        }

        var firstSegment = endpoint
            .Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static segment => !LooksLikeOption(segment));
        if (string.IsNullOrWhiteSpace(firstSegment))
        {
            return null;
        }

        var atIndex = firstSegment.LastIndexOf('@');
        if (atIndex >= 0 && atIndex < firstSegment.Length - 1)
        {
            firstSegment = firstSegment[(atIndex + 1)..];
        }

        if (LooksLikeUniversalClipboardRedisKey(firstSegment))
        {
            return null;
        }

        if (Uri.TryCreate(firstSegment, UriKind.Absolute, out var uri)
            && !string.IsNullOrWhiteSpace(uri.Host))
        {
            return new SafeRedisEndpointInfo(uri.Host, NormalizePort(uri.Port));
        }

        var portSeparator = firstSegment.LastIndexOf(':');
        var host = portSeparator >= 0 ? firstSegment[..portSeparator] : firstSegment;
        var port = TryReadPort(firstSegment, portSeparator);
        return string.IsNullOrWhiteSpace(host)
            ? null
            : new SafeRedisEndpointInfo(host, port);
    }

    public static SafeRedisEndpointInfo? FromEndPoint(EndPoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        return endpoint switch
        {
            DnsEndPoint dnsEndPoint => new SafeRedisEndpointInfo(
                dnsEndPoint.Host,
                NormalizePort(dnsEndPoint.Port)),
            IPEndPoint ipEndPoint => new SafeRedisEndpointInfo(
                ipEndPoint.Address.ToString(),
                NormalizePort(ipEndPoint.Port)),
            _ => FromEndpoint(endpoint.ToString())
        };
    }

    private static int? TryReadPort(string endpoint, int portSeparator)
    {
        if (portSeparator < 0 || portSeparator >= endpoint.Length - 1)
        {
            return null;
        }

        return int.TryParse(endpoint[(portSeparator + 1)..], out var port)
            ? NormalizePort(port)
            : null;
    }

    private static int? NormalizePort(int port)
    {
        return port is > 0 and <= 65535 ? port : null;
    }

    private static bool LooksLikeOption(string segment)
    {
        var equalsIndex = segment.IndexOf('=', StringComparison.Ordinal);
        if (equalsIndex <= 0)
        {
            return false;
        }

        var colonIndex = segment.IndexOf(':', StringComparison.Ordinal);
        return colonIndex < 0 || equalsIndex < colonIndex;
    }

    private static bool LooksLikeUniversalClipboardRedisKey(string segment)
        => segment.StartsWith("uc:", StringComparison.Ordinal)
            && segment.EndsWith(":clips", StringComparison.Ordinal);
}
