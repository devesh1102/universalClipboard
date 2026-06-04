using System.Globalization;

namespace UniversalClipboard.SystemServices;

public sealed class TimestampClipIdGenerator : IClipIdGenerator
{
    private const int MaxSameMillisecondSuffix = 9_999;
    private readonly object _gate = new();
    private readonly Dictionary<long, int> _suffixesByUnixTimeMilliseconds = new();

    public string NewClipId(DateTimeOffset createdUtc)
    {
        var utc = createdUtc.ToUniversalTime();
        var unixTimeMilliseconds = utc.ToUnixTimeMilliseconds();

        int suffix;
        lock (_gate)
        {
            if (_suffixesByUnixTimeMilliseconds.TryGetValue(unixTimeMilliseconds, out var lastSuffix))
            {
                if (lastSuffix == MaxSameMillisecondSuffix)
                {
                    throw new InvalidOperationException("Clip id suffix exhausted for the current millisecond.");
                }

                suffix = lastSuffix + 1;
            }
            else
            {
                suffix = 0;
            }

            _suffixesByUnixTimeMilliseconds[unixTimeMilliseconds] = suffix;
        }

        return FormattableString.Invariant($"{utc:yyyyMMddHHmmssfff}-{suffix:D4}");
    }
}
