using UniversalClipboard.Secrets;
using Xunit;

namespace UniversalClipboard.Tests.Secrets;

public sealed class WindowsSecretStoreOptionsTests
{
    [Fact]
    public void DefaultsUseCredentialManagerTargetAndNonJsonDpapiFallback()
    {
        var options = new WindowsSecretStoreOptions();

        Assert.Equal(
            WindowsSecretStoreOptions.DefaultRedisAccessKeyCredentialTarget,
            options.CredentialTarget);
        Assert.Equal(".dat", Path.GetExtension(options.DpapiFallbackFilePath));
        Assert.Contains(ApplicationMetadata.DisplayName, options.DpapiFallbackFilePath);
    }

    [Fact]
    public void CreatesScopedCredentialTarget()
    {
        var target = WindowsSecretStoreOptions.CreateRedisAccessKeyCredentialTarget("phase1a");

        Assert.Equal(
            $"{WindowsSecretStoreOptions.DefaultRedisAccessKeyCredentialTarget}:phase1a",
            target);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("bad namespace")]
    [InlineData("bad\nnamespace")]
    public void RejectsInvalidSyncNamespaceForCredentialTarget(string syncNamespace)
    {
        Assert.Throws<ArgumentException>(
            () => WindowsSecretStoreOptions.CreateRedisAccessKeyCredentialTarget(syncNamespace));
    }

    [Fact]
    public void RejectsJsonDpapiFallbackPath()
    {
        var jsonPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ApplicationMetadata.DisplayName,
            "redis-access-key.json");

        Assert.Throws<ArgumentException>(
            () => new WindowsSecretStoreOptions(dpapiFallbackFilePath: jsonPath));
    }

    [Fact]
    public void RejectsFallbackPathOutsideCurrentUserLocalAppData()
    {
        var sourcePath = Path.Combine(
            AppContext.BaseDirectory,
            "redis-access-key.dat");

        Assert.Throws<ArgumentException>(
            () => new WindowsSecretStoreOptions(dpapiFallbackFilePath: sourcePath));
    }

    [Fact]
    public void RejectsRelativeFallbackPath()
    {
        Assert.Throws<ArgumentException>(
            () => new WindowsSecretStoreOptions(dpapiFallbackFilePath: "redis-access-key.dat"));
    }

    [Fact]
    public async Task SaveRejectsBlankAccessKeyBeforeUsingWindowsStores()
    {
        var store = new WindowsSecretStore();

        await Assert.ThrowsAsync<ArgumentException>(
            async () => await store.SaveRedisAccessKeyAsync(string.Empty));
    }

    [Fact]
    public async Task DeleteIgnoresMissingDpapiFallbackDirectory()
    {
        var missingFallbackPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ApplicationMetadata.DisplayName,
            "missing-secret-test",
            Guid.NewGuid().ToString("N"),
            "redis-access-key.dat");
        var store = new WindowsSecretStore(new WindowsSecretStoreOptions(
            credentialTarget: $"UniversalClipboard:MissingFallback:{Guid.NewGuid():N}",
            dpapiFallbackFilePath: missingFallbackPath));

        await store.DeleteRedisAccessKeyAsync();
    }
}
