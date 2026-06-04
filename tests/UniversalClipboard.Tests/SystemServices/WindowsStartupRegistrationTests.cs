using UniversalClipboard.SystemServices;
using Xunit;

namespace UniversalClipboard.Tests.SystemServices;

public sealed class WindowsStartupRegistrationTests
{
    [Fact]
    public void BuildRunCommandQuotesExecutablePath()
    {
        var command = WindowsStartupRegistration.BuildRunCommand(
            @"C:\skillUp\AI app\azure-clipboard-plan\UniversalClipboard.exe");

        Assert.Equal(
            @"""C:\skillUp\AI app\azure-clipboard-plan\UniversalClipboard.exe""",
            command);
    }

    [Fact]
    public void BuildRunCommandRejectsMissingPath()
    {
        Assert.Throws<ArgumentException>(() => WindowsStartupRegistration.BuildRunCommand(" "));
    }
}
