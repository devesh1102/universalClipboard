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
    private string? _suppressedHash;
    private DateTimeOffset _expiresUtc;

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
        _suppressedHash = _hashProvider.ComputeSha256Hex(text);
        _expiresUtc = _clock.UtcNow.Add(_suppressionWindow);
    }

    public void Clear()
    {
        _suppressedHash = null;
        _expiresUtc = default;
    }

    public bool ShouldSuppress(ClipboardTextCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (_suppressedHash is null)
        {
            return false;
        }

        if (_clock.UtcNow > _expiresUtc)
        {
            Clear();
            return false;
        }

        return string.Equals(
            _suppressedHash,
            _hashProvider.ComputeSha256Hex(candidate.Text),
            StringComparison.Ordinal);
    }
}
