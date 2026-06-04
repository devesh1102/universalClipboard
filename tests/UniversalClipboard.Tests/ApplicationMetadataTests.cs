using UniversalClipboard;
using Xunit;

namespace UniversalClipboard.Tests;

public sealed class ApplicationMetadataTests
{
    [Fact]
    public void ScaffoldMetadataIdentifiesPhase1A()
    {
        Assert.Equal("UniversalClipboard", ApplicationMetadata.DisplayName);
        Assert.Contains("Phase 1A", ApplicationMetadata.Phase);
        Assert.Contains("not implemented", ApplicationMetadata.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }
}
