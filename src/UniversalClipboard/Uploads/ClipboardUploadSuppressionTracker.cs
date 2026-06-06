using UniversalClipboard.Clipboard;
using UniversalClipboard.Hashing;
using UniversalClipboard.SystemServices;

namespace UniversalClipboard.Uploads;

public sealed class ClipboardUploadSuppressionTracker
{
    public static readonly TimeSpan DefaultSuppressionWindow = TimeSpan.FromSeconds(5);

    private readonly IClipHashProvider _hashProvider;
    private readonly IClock _clock;
    private readonly TimeSpan _suppressionWindow;
    private readonly Dictionary<string, DateTimeOffset> _suppressedHashes = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    public ClipboardUploadSuppressionTracker(
        IClipHashProvider hashProvider,
        IClock clock)
        : this(hashProvider, clock, DefaultSuppressionWindow)
    {
    }

    internal ClipboardUploadSuppressionTracker(
        IClipHashProvider hashProvider,
        IClock clock,
        TimeSpan suppressionWindow)
    {
        if (suppressionWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(suppressionWindow), "Suppression window must be positive.");
        }

        _hashProvider = hashProvider ?? throw new ArgumentNullException(nameof(hashProvider));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _suppressionWindow = suppressionWindow;
    }

    public void SuppressText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var hash = _hashProvider.ComputeSha256Hex(text);
        var now = _clock.UtcNow;
        var expires = now.Add(_suppressionWindow);
        lock (_lock)
        {
            PruneExpired(now);
            _suppressedHashes[hash] = expires;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _suppressedHashes.Clear();
        }
    }

    public bool ShouldSuppress(ClipboardTextCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var hash = _hashProvider.ComputeSha256Hex(candidate.Text);
        var now = _clock.UtcNow;
        lock (_lock)
        {
            PruneExpired(now);
            return _suppressedHashes.ContainsKey(hash);
        }
    }

    private void PruneExpired(DateTimeOffset now)
    {
        List<string>? toRemove = null;
        foreach (var (hash, expires) in _suppressedHashes)
        {
            if (now > expires)
            {
                (toRemove ??= []).Add(hash);
            }
        }
        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                _suppressedHashes.Remove(key);
            }
        }
    }
}
