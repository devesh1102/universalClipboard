namespace UniversalClipboard.Hashing;

public interface IClipHashProvider
{
    string ComputeSha256Hex(string text);
}
