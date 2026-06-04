namespace UniversalClipboard.Configuration;

public interface IAppConfigStore
{
    ValueTask<AppConfig?> LoadAsync(CancellationToken cancellationToken = default);

    ValueTask SaveAsync(AppConfig config, CancellationToken cancellationToken = default);
}
