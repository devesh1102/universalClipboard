using UniversalClipboard.Configuration;
using UniversalClipboard.Redis;
using UniversalClipboard.Secrets;
using Xunit;

namespace UniversalClipboard.Tests.Redis;

public sealed class RedisConnectionOptionsFactoryTests
{
    [Fact]
    public async Task CreateAsyncForcesTlsAndDisablesAdmin()
    {
        var factory = new RedisConnectionOptionsFactory(new FakeSecretStore("stored-access-key"));

        var result = await factory.CreateAsync(Config(
            "example.redis.cache.windows.net:6379,ssl=false,allowAdmin=true,abortConnect=false"));

        Assert.True(result.ConfigurationOptions.Ssl);
        Assert.False(result.ConfigurationOptions.AllowAdmin);
        Assert.Equal("stored-access-key", result.ConfigurationOptions.Password);
    }

    [Fact]
    public async Task CreateAsyncExposesOnlySafeEndpointDiagnostics()
    {
        var factory = new RedisConnectionOptionsFactory(new FakeSecretStore("stored-access-key"));

        var result = await factory.CreateAsync(Config(
            "example.redis.cache.windows.net:6380,ssl=false,allowAdmin=true"));

        Assert.Equal("example.redis.cache.windows.net", result.Diagnostics.Host);
        Assert.Equal(6380, result.Diagnostics.Port);
        Assert.Equal("example.redis.cache.windows.net:6380", result.Diagnostics.SafeEndpoint);
        Assert.True(result.Diagnostics.Ssl);
        Assert.False(result.Diagnostics.AllowAdmin);
        Assert.DoesNotContain("stored-access-key", result.Diagnostics.ToString());
        Assert.DoesNotContain("password", result.Diagnostics.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stored-access-key", result.ToString());
    }

    [Fact]
    public async Task CreateAsyncThrowsSanitizedErrorWhenSecretStoreHasNoKey()
    {
        var factory = new RedisConnectionOptionsFactory(new FakeSecretStore(null));

        var exception = await Assert.ThrowsAsync<RedisConnectionOptionsException>(
            async () => await factory.CreateAsync(Config("example.redis.cache.windows.net:6380")));

        Assert.Equal(RedisConnectionOptionsIssueCode.RedisAccessKeyMissing, exception.Code);
        Assert.Contains("example.redis.cache.windows.net:6380", exception.Message);
        Assert.DoesNotContain("password", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stored-access-key", exception.Message);
    }

    [Fact]
    public async Task CreateAsyncRejectsSecretBearingEndpointWithoutLeakingSecret()
    {
        var factory = new RedisConnectionOptionsFactory(new FakeSecretStore("stored-access-key"));

        var exception = await Assert.ThrowsAsync<AppConfigValidationException>(
            async () => await factory.CreateAsync(Config(
                "example.redis.cache.windows.net:6380,password=super-secret,ssl=false")));

        Assert.Contains(
            exception.Result.Issues,
            issue => issue.Code == AppConfigIssueCode.RedisEndpointContainsSecret);
        Assert.DoesNotContain("super-secret", exception.Message);
        Assert.DoesNotContain("password=super-secret", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateAsyncParsesRedisUriEndpoint()
    {
        var factory = new RedisConnectionOptionsFactory(new FakeSecretStore("stored-access-key"));

        var result = await factory.CreateAsync(Config("rediss://example.redis.cache.windows.net:6380"));

        Assert.Equal("example.redis.cache.windows.net", result.Diagnostics.Host);
        Assert.Equal(6380, result.Diagnostics.Port);
        Assert.True(result.ConfigurationOptions.Ssl);
    }

    private static AppConfig Config(string redisEndpoint) => new()
    {
        SyncNamespace = "dev",
        RedisEndpoint = redisEndpoint,
        UploadEnabled = true
    };

    private sealed class FakeSecretStore(string? accessKey) : ISecretStore
    {
        public ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => ValueTask.FromResult(accessKey);

        public ValueTask SaveRedisAccessKeyAsync(
            string accessKey,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
