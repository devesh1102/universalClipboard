using UniversalClipboard.Hashing;
using Xunit;

namespace UniversalClipboard.Tests.Hashing;

public sealed class Sha256ClipHashProviderTests
{
    private readonly IClipHashProvider _hashProvider = new Sha256ClipHashProvider();

    [Fact]
    public void ComputeSha256HexUsesUtf8Bytes()
    {
        var hash = _hashProvider.ComputeSha256Hex("hello");

        Assert.Equal("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", hash);
    }

    [Fact]
    public void ComputeSha256HexDoesNotTrimOrNormalizeText()
    {
        var hashes = new[]
        {
            _hashProvider.ComputeSha256Hex("hello"),
            _hashProvider.ComputeSha256Hex("hello "),
            _hashProvider.ComputeSha256Hex("hello\n"),
            _hashProvider.ComputeSha256Hex("hello\r\n"),
            _hashProvider.ComputeSha256Hex("HELLO")
        };

        Assert.Equal(hashes.Length, hashes.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("5e3235a8346e5a4585f8c58562f5052b8fe26a3bb122e1e96c76784964dfc461", hashes[1]);
        Assert.Equal("5891b5b522d5df086d0ff0b110fbd9d21bb4fc7163af34d08286a2e846f6be03", hashes[2]);
        Assert.Equal("cd2eca3535741f27a8ae40c31b0c41d4057a7a7b912b33b9aed86485d1c84676", hashes[3]);
        Assert.Equal("3733cd977ff8eb18b987357e22ced99f46097f31ecb239e878ae63760e83e4d5", hashes[4]);
    }

    [Fact]
    public void ComputeSha256HexPreservesEmojiAndMultilineText()
    {
        var hash = _hashProvider.ComputeSha256Hex("😀\r\nsecond line\nthird");

        Assert.Equal("307a193685580ff14356aa9240441b19939827070d0066d791f27b43ce895dcb", hash);
    }
}
