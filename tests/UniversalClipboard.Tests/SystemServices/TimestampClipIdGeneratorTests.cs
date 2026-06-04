using UniversalClipboard.SystemServices;
using Xunit;

namespace UniversalClipboard.Tests.SystemServices;

public sealed class TimestampClipIdGeneratorTests
{
    [Fact]
    public void NewClipIdUsesUtcTimestampAndSameMillisecondSuffix()
    {
        var generator = new TimestampClipIdGenerator();
        var createdUtc = DateTimeOffset.Parse("2025-01-01T00:00:00.123+00:00");

        var first = generator.NewClipId(createdUtc);
        var second = generator.NewClipId(createdUtc);
        var third = generator.NewClipId(createdUtc.AddMilliseconds(1));

        Assert.Equal("20250101000000123-0000", first);
        Assert.Equal("20250101000000123-0001", second);
        Assert.Equal("20250101000000124-0000", third);
        Assert.Equal(3, new[] { first, second, third }.Distinct().Count());
        Assert.True(string.CompareOrdinal(first, second) < 0);
        Assert.True(string.CompareOrdinal(second, third) < 0);
    }

    [Fact]
    public void NewClipIdNormalizesNonUtcInput()
    {
        var generator = new TimestampClipIdGenerator();
        var createdWithOffset = DateTimeOffset.Parse("2025-01-01T02:00:00.123+02:00");

        var clipId = generator.NewClipId(createdWithOffset);

        Assert.Equal("20250101000000123-0000", clipId);
    }

    [Fact]
    public void NewClipIdKeepsSuffixPerMillisecond()
    {
        var generator = new TimestampClipIdGenerator();
        var createdUtc = DateTimeOffset.Parse("2025-01-01T00:00:00.123+00:00");

        var first = generator.NewClipId(createdUtc);
        _ = generator.NewClipId(createdUtc.AddMilliseconds(1));
        var secondForSameMillisecond = generator.NewClipId(createdUtc);

        Assert.Equal("20250101000000123-0000", first);
        Assert.Equal("20250101000000123-0001", secondForSameMillisecond);
    }
}
