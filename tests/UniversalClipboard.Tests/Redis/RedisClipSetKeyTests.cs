using UniversalClipboard.Redis;
using Xunit;

namespace UniversalClipboard.Tests.Redis;

public sealed class RedisClipSetKeyTests
{
    [Fact]
    public void ForNamespaceBuildsSingleSortedSetKey()
    {
        Assert.Equal("uc:dev:clips", RedisClipSetKey.ForNamespace("dev"));
        Assert.Equal("uc:team.dev_01:clips", RedisClipSetKey.ForNamespace("team.dev_01"));
    }

    [Fact]
    public void ForNamespaceAllowsMaximumLengthNamespace()
    {
        var syncNamespace = new string('a', RedisClipSetKey.MaxSyncNamespaceLength);

        var key = RedisClipSetKey.ForNamespace(syncNamespace);

        Assert.Equal($"uc:{syncNamespace}:clips", key);
    }

    [Fact]
    public void ForNamespaceRejectsMissingNamespace()
    {
        Assert.Throws<ArgumentException>(() => RedisClipSetKey.ForNamespace(" "));
    }

    [Theory]
    [InlineData("bad namespace")]
    [InlineData("bad:namespace")]
    [InlineData("bad/namespace")]
    [InlineData("bad{namespace}")]
    [InlineData("bad\nnamespace")]
    public void ForNamespaceRejectsUnsafeNamespace(string syncNamespace)
    {
        Assert.False(RedisClipSetKey.IsValidNamespace(syncNamespace));
        Assert.Throws<ArgumentException>(() => RedisClipSetKey.ForNamespace(syncNamespace));
    }

    [Fact]
    public void ForNamespaceRejectsNamespaceLongerThanMaximum()
    {
        var syncNamespace = new string('a', RedisClipSetKey.MaxSyncNamespaceLength + 1);

        Assert.False(RedisClipSetKey.IsValidNamespace(syncNamespace));
        Assert.Throws<ArgumentException>(() => RedisClipSetKey.ForNamespace(syncNamespace));
    }
}
