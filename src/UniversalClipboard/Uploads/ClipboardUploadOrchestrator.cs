using System.Net.Sockets;
using StackExchange.Redis;
using UniversalClipboard.Clipboard;
using UniversalClipboard.Clips;
using UniversalClipboard.Configuration;
using UniversalClipboard.Hashing;
using UniversalClipboard.Redis;
using UniversalClipboard.Status;
using UniversalClipboard.SystemServices;

namespace UniversalClipboard.Uploads;

public sealed class ClipboardUploadOrchestrator : IClipboardUploadOrchestrator, IDisposable
{
    private readonly IAppConfigStore _configStore;
    private readonly RedisConnectionOptionsFactory _connectionOptionsFactory;
    private readonly IRedisClipUploadClient _redisClipUploadClient;
    private readonly IClipboardUploadDeduplicationTracker _deduplicationTracker;
    private readonly IClipHashProvider _hashProvider;
    private readonly IClipIdGenerator _clipIdGenerator;
    private readonly IClock _clock;
    private readonly IAppStatusUpdateSink _statusUpdates;
    private readonly string _sourceMachine;
    private readonly SemaphoreSlim _uploadGate = new(1, 1);
    private bool _disposed;

    public ClipboardUploadOrchestrator(
        IAppConfigStore configStore,
        RedisConnectionOptionsFactory connectionOptionsFactory,
        IRedisClipUploadClient redisClipUploadClient,
        IClipboardUploadDeduplicationTracker deduplicationTracker,
        IClipHashProvider hashProvider,
        IClipIdGenerator clipIdGenerator,
        IClock clock,
        IAppStatusUpdateSink statusUpdates,
        string? sourceMachine = null)
    {
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        _connectionOptionsFactory = connectionOptionsFactory ?? throw new ArgumentNullException(nameof(connectionOptionsFactory));
        _redisClipUploadClient = redisClipUploadClient ?? throw new ArgumentNullException(nameof(redisClipUploadClient));
        _deduplicationTracker = deduplicationTracker ?? throw new ArgumentNullException(nameof(deduplicationTracker));
        _hashProvider = hashProvider ?? throw new ArgumentNullException(nameof(hashProvider));
        _clipIdGenerator = clipIdGenerator ?? throw new ArgumentNullException(nameof(clipIdGenerator));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _statusUpdates = statusUpdates ?? throw new ArgumentNullException(nameof(statusUpdates));
        _sourceMachine = string.IsNullOrWhiteSpace(sourceMachine)
            ? Environment.MachineName
            : sourceMachine.Trim();
    }

    public async Task<ClipboardUploadResult> UploadAsync(
        ClipboardTextCandidate candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            await _uploadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await UploadCoreAsync(candidate, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _uploadGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return ReportFailed(
                ClipboardUploadFailureReason.Cancelled,
                candidate.Utf8ByteLength);
        }
        catch (AppConfigValidationException)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.NotConfigured,
                candidate.Utf8ByteLength);
        }
        catch (InvalidDataException)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.NotConfigured,
                candidate.Utf8ByteLength);
        }
        catch (RedisConnectionOptionsException exception)
            when (exception.Code == RedisConnectionOptionsIssueCode.RedisAccessKeyMissing)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.MissingSecret,
                candidate.Utf8ByteLength);
        }
        catch (RedisConnectionOptionsException)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.NotConfigured,
                candidate.Utf8ByteLength);
        }
        catch (Exception exception) when (IsRedisUnavailable(exception))
        {
            return ReportFailed(
                ClipboardUploadFailureReason.RedisUnavailable,
                candidate.Utf8ByteLength);
        }
        catch
        {
            return ReportFailed(
                ClipboardUploadFailureReason.Unknown,
                candidate.Utf8ByteLength);
        }
    }

    public void Dispose()
    {
        _uploadGate.Dispose();
        _disposed = true;
    }

    private async Task<ClipboardUploadResult> UploadCoreAsync(
        ClipboardTextCandidate candidate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var config = await _configStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (config is null)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.NotConfigured,
                candidate.Utf8ByteLength);
        }

        var validation = config.Validate();
        if (!validation.IsValid)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.NotConfigured,
                candidate.Utf8ByteLength,
                config.RedisEndpoint);
        }

        if (!config.UploadEnabled)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.AppPaused,
                candidate.Utf8ByteLength,
                config.RedisEndpoint);
        }

        var policyDecision = ClipboardUploadPolicy.Evaluate(
            candidate,
            maxTextBytes: config.MaxTextBytes);
        if (policyDecision.ShouldSkip)
        {
            return ReportSkipped(
                policyDecision.SkipReason!.Value,
                policyDecision.TextByteLength,
                config.RedisEndpoint);
        }

        var sha256Hex = _hashProvider.ComputeSha256Hex(candidate.Text);
        var duplicateDecision = ClipboardUploadPolicy.Evaluate(
            candidate,
            _deduplicationTracker.IsDuplicateHash(sha256Hex),
            config.MaxTextBytes);
        if (duplicateDecision.ShouldSkip)
        {
            return ReportSkipped(
                duplicateDecision.SkipReason!.Value,
                duplicateDecision.TextByteLength,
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
            return ReportSkipped(
                ClipboardUploadSkipReason.MissingSecret,
                duplicateDecision.TextByteLength,
                config.RedisEndpoint);
        }
        catch (RedisConnectionOptionsException)
        {
            return ReportSkipped(
                ClipboardUploadSkipReason.NotConfigured,
                duplicateDecision.TextByteLength,
                config.RedisEndpoint);
        }

        var createdUtc = _clock.UtcNow;
        var record = new ClipRecord
        {
            ClipId = _clipIdGenerator.NewClipId(createdUtc),
            SyncNamespace = config.SyncNamespace,
            CreatedUtc = createdUtc,
            SourceMachine = _sourceMachine,
            Text = candidate.Text,
            TextByteLength = duplicateDecision.TextByteLength,
            Sha256 = sha256Hex
        };

        ReportStatus(
            AppStatusState.Uploading,
            textByteLength: record.TextByteLength,
            redisEndpoint: config.RedisEndpoint);

        try
        {
            await _redisClipUploadClient
                .WriteAsync(
                    record,
                    connectionOptions,
                    new RedisClipWriteOptions(config.HistoryLimit),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsRedisUnavailable(exception))
        {
            return ReportFailed(
                ClipboardUploadFailureReason.RedisUnavailable,
                record.TextByteLength,
                config.RedisEndpoint);
        }

        var result = ClipboardUploadResult.Uploaded(record.ClipId, record.TextByteLength);
        _deduplicationTracker.RecordUploadResult(sha256Hex, result);

        ReportStatus(
            AppStatusState.UploadSucceeded,
            textByteLength: record.TextByteLength,
            redisEndpoint: config.RedisEndpoint);

        return result;
    }

    private ClipboardUploadResult ReportSkipped(
        ClipboardUploadSkipReason reason,
        int? textByteLength,
        string? redisEndpoint = null)
    {
        var result = ClipboardUploadResult.Skipped(reason, textByteLength);
        var state = reason switch
        {
            ClipboardUploadSkipReason.NotConfigured or ClipboardUploadSkipReason.MissingSecret
                => AppStatusState.NotConfigured,
            ClipboardUploadSkipReason.AppPaused => AppStatusState.Paused,
            _ => AppStatusState.UploadSkipped
        };

        ReportStatus(
            state,
            textByteLength,
            skipReason: reason,
            redisEndpoint: redisEndpoint);

        return result;
    }

    private ClipboardUploadResult ReportFailed(
        ClipboardUploadFailureReason reason,
        int? textByteLength,
        string? redisEndpoint = null)
    {
        var result = ClipboardUploadResult.Failed(reason, textByteLength);
        ReportStatus(
            AppStatusState.UploadFailed,
            textByteLength,
            failureReason: reason,
            redisEndpoint: redisEndpoint);
        return result;
    }

    private void ReportStatus(
        AppStatusState state,
        int? textByteLength = null,
        ClipboardUploadSkipReason? skipReason = null,
        ClipboardUploadFailureReason? failureReason = null,
        string? redisEndpoint = null)
    {
        _statusUpdates.Report(SafeStatusUpdate.ForState(
            state,
            _clock.UtcNow,
            textByteLength,
            skipReason,
            failureReason,
            redisEndpoint));
    }

    private static bool IsRedisUnavailable(Exception exception) =>
        exception is RedisException
            or SocketException
            or IOException
            or TimeoutException;
}
