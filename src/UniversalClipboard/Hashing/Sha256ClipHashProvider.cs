using System.Security.Cryptography;
using System.Text;

namespace UniversalClipboard.Hashing;

public sealed class Sha256ClipHashProvider : IClipHashProvider
{
    public string ComputeSha256Hex(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));

        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
