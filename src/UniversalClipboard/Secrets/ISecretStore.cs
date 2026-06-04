namespace UniversalClipboard.Secrets;

public interface ISecretStore
{
    ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default);

    ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default);

    ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default);
}
