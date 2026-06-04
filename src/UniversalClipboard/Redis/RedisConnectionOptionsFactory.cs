using UniversalClipboard.Configuration;
using UniversalClipboard.Secrets;

namespace UniversalClipboard.Redis;

public sealed class RedisConnectionOptionsFactory
{
    private readonly ISecretStore _secretStore;

    public RedisConnectionOptionsFactory(ISecretStore secretStore)
    {
        _secretStore = secretStore ?? throw new ArgumentNullException(nameof(secretStore));
    }

    public async ValueTask<RedisConnectionOptions> CreateAsync(
        AppConfig config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        var validation = config.Validate();
        if (!validation.IsValid)
        {
            throw new AppConfigValidationException(validation);
        }

        if (string.IsNullOrWhiteSpace(config.RedisEndpoint))
        {
            throw new RedisConnectionOptionsException(
                RedisConnectionOptionsIssueCode.RedisEndpointRequired,
                "Redis endpoint is required before connection options can be created.");
        }

        if (!RedisEndpointConfiguration.TryParseNonSecret(
                config.RedisEndpoint,
                out var configurationOptions)
            || configurationOptions is null)
        {
            throw new RedisConnectionOptionsException(
                RedisConnectionOptionsIssueCode.RedisEndpointInvalid,
                "Redis endpoint could not be parsed as a non-secret endpoint or connection string.");
        }

        configurationOptions.Ssl = true;
        configurationOptions.AllowAdmin = false;

        var diagnostics = RedisConnectionDiagnostics.FromConfigurationOptions(configurationOptions);
        var accessKey = await _secretStore.GetRedisAccessKeyAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessKey))
        {
            throw new RedisConnectionOptionsException(
                RedisConnectionOptionsIssueCode.RedisAccessKeyMissing,
                $"Redis access key is missing from the secret store for {diagnostics.SafeEndpoint}.");
        }

        configurationOptions.Password = accessKey;
        return new RedisConnectionOptions(configurationOptions, diagnostics);
    }
}
