namespace UniversalClipboard.SystemServices;

public interface IClipIdGenerator
{
    string NewClipId(DateTimeOffset createdUtc);
}
