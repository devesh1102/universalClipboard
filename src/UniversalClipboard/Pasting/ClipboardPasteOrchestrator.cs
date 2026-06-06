using System.Net.Sockets;
using StackExchange.Redis;
using UniversalClipboard.Clips;
using UniversalClipboard.Configuration;
using UniversalClipboard.Redis;

namespace UniversalClipboard.Pasting;

public interface IClipboardPasteOrchestrator
{
    Task<ClipboardHistoryReadResult> ReadRecentAsync(
        int maxItemCount,
        CancellationToken cancellationToken = default);
}

public sealed class ClipboardPasteOrchestrator : IClipboardPasteOrchestrator
{
    private readonly IAppConfigStore _configStore;
    private readonly RedisConnectionOptionsFactory _connectionOptionsFactory;
    private readonly IRedisClipReadClient _redisClipReadClient;

    public ClipboardPasteOrchestrator(
        IAppConfigStore configStore,
        RedisConnectionOptionsFactory connectionOptionsFactory,
        IRedisClipReadClient redisClipReadClient)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        _connectionOptionsFactory = connectionOptionsFactory ?? throw new ArgumentNullException(nameof(connectionOptionsFactory));
        _redisClipReadClient = redisClipReadClient ?? throw new ArgumentNullException(nameof(redisClipReadClient));
    }

    public async Task<ClipboardHistoryReadResult> ReadRecentAsync(
        int maxItemCount,
        CancellationToken cancellationToken = default)
    {
        if (maxItemCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxItemCount), "Max item count must be positive.");
        }

        try
        {
            var config = await _configStore
                .LoadAsync(cancellationToken)
                .ConfigureAwait(false);
            if (config is null)
            {
                return ClipboardHistoryReadResult.Skipped(ClipboardPasteSkipReason.NotConfigured);
            }

            var validation = config.Validate();
            if (!validation.IsValid)
            {
                return ClipboardHistoryReadResult.Skipped(
                    ClipboardPasteSkipReason.NotConfigured,
                    config.RedisEndpoint);
            }

            RedisConnectionOptions connectionOptions;
            try
            {
                connectionOptions = await _connectionOptionsFactory
                    .CreateAsync(config, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (RedisConnectionOptionsException exception)
                when (exception.Code == RedisConnectionOptionsIssueCode.RedisAccessKeyMissing)
            {
                return ClipboardHistoryReadResult.Skipped(
                    ClipboardPasteSkipReason.MissingSecret,
                    config.RedisEndpoint);
            }
            catch (RedisConnectionOptionsException)
            {
                return ClipboardHistoryReadResult.Skipped(
                    ClipboardPasteSkipReason.NotConfigured,
                    config.RedisEndpoint);
            }

            var records = await _redisClipReadClient
                .ReadRecentAsync(
                    connectionOptions,
                    config.SyncNamespace,
                    maxItemCount,
                    cancellationToken)
                .ConfigureAwait(false);

            if (records.Count == 0)
            {
                return ClipboardHistoryReadResult.Skipped(
                    ClipboardPasteSkipReason.NoClip,
                    config.RedisEndpoint);
            }

            return ClipboardHistoryReadResult.Found(
                CreateHistoryItems(records),
                config.RedisEndpoint);
        }
        catch (OperationCanceledException)
        {
            return ClipboardHistoryReadResult.Failed(ClipboardPasteFailureReason.Cancelled);
        }
        catch (AppConfigValidationException)
        {
            return ClipboardHistoryReadResult.Skipped(ClipboardPasteSkipReason.NotConfigured);
        }
        catch (InvalidDataException)
        {
            return ClipboardHistoryReadResult.Skipped(ClipboardPasteSkipReason.NotConfigured);
        }
        catch (Exception exception) when (IsRedisUnavailable(exception))
        {
            return ClipboardHistoryReadResult.Failed(ClipboardPasteFailureReason.RedisUnavailable);
        }
        catch
        {
            return ClipboardHistoryReadResult.Failed(ClipboardPasteFailureReason.Unknown);
        }
    }

    private static bool IsRedisUnavailable(Exception exception) =>
        exception is RedisException
            or SocketException
            or IOException
            or TimeoutException;

    private static IReadOnlyList<ClipboardHistoryItem> CreateHistoryItems(
        IReadOnlyList<ClipRecord> records)
    {
        var items = new List<ClipboardHistoryItem>(records.Count);
        var seenTexts = new HashSet<string>(StringComparer.Ordinal);
        var seenHashes = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var record in records)
        {
            var normalizedHash = NormalizeSha256(record.Sha256);
            if (normalizedHash is not null
                && seenHashes.TryGetValue(normalizedHash, out var existingText)
                && string.Equals(existingText, record.Text, StringComparison.Ordinal))
            {
                continue;
            }

            if (!seenTexts.Add(record.Text))
            {
                continue;
            }

            if (normalizedHash is not null)
            {
                seenHashes.TryAdd(normalizedHash, record.Text);
            }

            items.Add(new ClipboardHistoryItem(
                record.Text,
                record.TextByteLength,
                record.CreatedUtc));
        }

        return items.ToArray();
    }

    private static string? NormalizeSha256(string? sha256)
    {
        if (string.IsNullOrEmpty(sha256) || sha256.Length != 64)
        {
            return null;
        }

        foreach (var character in sha256)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return null;
            }
        }

        return sha256.ToLowerInvariant();
    }
}
