using UniversalClipboard;
using Xunit;

namespace UniversalClipboard.Tests;

public sealed class SingleInstanceGuardTests
{
    [Fact]
    public void AcquireAllowsOnlyOneHolderForMutexName()
    {
        var mutexName = $@"Local\UniversalClipboard.Tests.{Guid.NewGuid():N}";

        using var first = SingleInstanceGuard.Acquire(mutexName);
        using var second = SingleInstanceGuard.Acquire(mutexName);

        Assert.True(first.HasHandle);
        Assert.False(second.HasHandle);
    }

    [Fact]
    public void AcquireAllowsNewHolderAfterDispose()
    {
        var mutexName = $@"Local\UniversalClipboard.Tests.{Guid.NewGuid():N}";

        using (var first = SingleInstanceGuard.Acquire(mutexName))
        {
            Assert.True(first.HasHandle);
        }

        using var second = SingleInstanceGuard.Acquire(mutexName);

        Assert.True(second.HasHandle);
    }
}
