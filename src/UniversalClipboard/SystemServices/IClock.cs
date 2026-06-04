namespace UniversalClipboard.SystemServices;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
