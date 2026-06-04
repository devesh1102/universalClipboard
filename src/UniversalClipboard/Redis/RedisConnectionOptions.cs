using StackExchange.Redis;

namespace UniversalClipboard.Redis;

public sealed record RedisConnectionOptions(
    ConfigurationOptions ConfigurationOptions,
    RedisConnectionDiagnostics Diagnostics)
{
    public override string ToString() => Diagnostics.ToString();
}
