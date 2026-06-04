using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace UniversalClipboard.Secrets;

public sealed class WindowsSecretStore : ISecretStore
{
    private const string RedisCredentialUserName = "redis";

    private readonly WindowsCredentialManager _credentialManager;
    private readonly DpapiCurrentUserSecretFile _dpapiFallback;
    private readonly WindowsSecretStoreOptions _options;

    public WindowsSecretStore()
        : this(new WindowsSecretStoreOptions())
    {
    }

    public WindowsSecretStore(WindowsSecretStoreOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _credentialManager = new WindowsCredentialManager();
        _dpapiFallback = new DpapiCurrentUserSecretFile(_options.DpapiFallbackFilePath);
    }

    public async ValueTask<string?> GetRedisAccessKeyAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var credentialSecret = _credentialManager.Read(_options.CredentialTarget);
            if (credentialSecret is not null)
            {
                return credentialSecret;
            }
        }
        catch (CredentialManagerUnavailableException)
        {
            return await _dpapiFallback.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        return await _dpapiFallback.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask SaveRedisAccessKeyAsync(string accessKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessKey);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            _credentialManager.Write(_options.CredentialTarget, RedisCredentialUserName, accessKey);
        }
        catch (SecretStoreException)
        {
            await _dpapiFallback.SaveAsync(accessKey, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _dpapiFallback.DeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DeleteRedisAccessKeyAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            _credentialManager.Delete(_options.CredentialTarget);
        }
        catch (CredentialManagerUnavailableException)
        {
            // In fallback mode, Credential Manager is not the active source of truth.
        }

        await _dpapiFallback.DeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed class DpapiCurrentUserSecretFile
    {
        private readonly string _path;

        public DpapiCurrentUserSecretFile(string path)
        {
            _path = path;
        }

        public async ValueTask<string?> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!File.Exists(_path))
            {
                return null;
            }

            byte[]? protectedBytes = null;
            byte[]? plaintextBytes = null;

            try
            {
                protectedBytes = await File.ReadAllBytesAsync(_path, cancellationToken).ConfigureAwait(false);
                if (protectedBytes.Length == 0)
                {
                    throw new SecretStoreException("The DPAPI-protected Redis access key fallback file is empty.");
                }

                plaintextBytes = ProtectedData.Unprotect(
                    protectedBytes,
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser);

                return Encoding.UTF8.GetString(plaintextBytes);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SecretStoreException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new SecretStoreException(
                    "Failed to read the DPAPI-protected Redis access key fallback.",
                    ex);
            }
            finally
            {
                if (protectedBytes is not null)
                {
                    CryptographicOperations.ZeroMemory(protectedBytes);
                }

                if (plaintextBytes is not null)
                {
                    CryptographicOperations.ZeroMemory(plaintextBytes);
                }
            }
        }

        public async ValueTask SaveAsync(string secret, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            byte[]? plaintextBytes = null;
            byte[]? protectedBytes = null;
            string? temporaryPath = null;

            try
            {
                plaintextBytes = Encoding.UTF8.GetBytes(secret);
                protectedBytes = ProtectedData.Protect(
                    plaintextBytes,
                    optionalEntropy: null,
                    DataProtectionScope.CurrentUser);

                var directory = Path.GetDirectoryName(_path)
                    ?? throw new SecretStoreException("DPAPI fallback path must include a directory.");
                Directory.CreateDirectory(directory);

                temporaryPath = Path.Combine(
                    directory,
                    $"{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");

                await using (var stream = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await stream.WriteAsync(protectedBytes, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                if (File.Exists(_path))
                {
                    File.Replace(temporaryPath, _path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(temporaryPath, _path);
                }

                temporaryPath = null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SecretStoreException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new SecretStoreException(
                    "Failed to save the DPAPI-protected Redis access key fallback.",
                    ex);
            }
            finally
            {
                if (temporaryPath is not null && File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }

                if (plaintextBytes is not null)
                {
                    CryptographicOperations.ZeroMemory(plaintextBytes);
                }

                if (protectedBytes is not null)
                {
                    CryptographicOperations.ZeroMemory(protectedBytes);
                }
            }
        }

        public ValueTask DeleteAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (!File.Exists(_path))
                {
                    return ValueTask.CompletedTask;
                }

                File.Delete(_path);
                return ValueTask.CompletedTask;
            }
            catch (DirectoryNotFoundException)
            {
                return ValueTask.CompletedTask;
            }
            catch (Exception ex)
            {
                throw new SecretStoreException(
                    "Failed to delete the DPAPI-protected Redis access key fallback.",
                    ex);
            }
        }
    }

    private sealed class WindowsCredentialManager
    {
        private const int CredentialTypeGeneric = 1;
        private const int CredentialPersistLocalMachine = 2;
        private const int ErrorNotFound = 1168;
        private const int ErrorNoSuchLogonSession = 1312;
        private const int ErrorServiceDisabled = 1058;
        private const int RpcServerUnavailable = 1722;
        private const int MaxCredentialBlobBytes = 2560;

        public string? Read(string target)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager is only available on Windows.");
            }

            IntPtr credentialPointer = IntPtr.Zero;

            try
            {
                if (!CredRead(target, CredentialTypeGeneric, 0, out credentialPointer))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorNotFound)
                    {
                        return null;
                    }

                    throw CreateException("read", error);
                }

                var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
                if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0)
                {
                    throw new SecretStoreException("Windows Credential Manager Redis access key entry is empty.");
                }

                if (credential.CredentialBlobSize > MaxCredentialBlobBytes)
                {
                    throw new SecretStoreException("Windows Credential Manager Redis access key entry is larger than expected.");
                }

                var secretBytes = new byte[credential.CredentialBlobSize];
                try
                {
                    Marshal.Copy(credential.CredentialBlob, secretBytes, 0, secretBytes.Length);
                    return Encoding.UTF8.GetString(secretBytes);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(secretBytes);
                }
            }
            catch (DllNotFoundException ex)
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager API is unavailable.", ex);
            }
            catch (EntryPointNotFoundException ex)
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager API is unavailable.", ex);
            }
            finally
            {
                if (credentialPointer != IntPtr.Zero)
                {
                    CredFree(credentialPointer);
                }
            }
        }

        public void Write(string target, string userName, string secret)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager is only available on Windows.");
            }

            var secretBytes = Encoding.UTF8.GetBytes(secret);
            if (secretBytes.Length > MaxCredentialBlobBytes)
            {
                CryptographicOperations.ZeroMemory(secretBytes);
                throw new SecretStoreException("Redis access key is too large for Windows Credential Manager.");
            }

            var blobPointer = IntPtr.Zero;
            try
            {
                blobPointer = Marshal.AllocHGlobal(secretBytes.Length);
                Marshal.Copy(secretBytes, 0, blobPointer, secretBytes.Length);

                var credential = new NativeCredential
                {
                    Type = CredentialTypeGeneric,
                    TargetName = target,
                    CredentialBlobSize = (uint)secretBytes.Length,
                    CredentialBlob = blobPointer,
                    Persist = CredentialPersistLocalMachine,
                    UserName = userName
                };

                if (!CredWrite(ref credential, 0))
                {
                    throw CreateException("write", Marshal.GetLastWin32Error());
                }
            }
            catch (DllNotFoundException ex)
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager API is unavailable.", ex);
            }
            catch (EntryPointNotFoundException ex)
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager API is unavailable.", ex);
            }
            finally
            {
                if (blobPointer != IntPtr.Zero)
                {
                    Marshal.Copy(new byte[secretBytes.Length], 0, blobPointer, secretBytes.Length);
                    Marshal.FreeHGlobal(blobPointer);
                }

                CryptographicOperations.ZeroMemory(secretBytes);
            }
        }

        public void Delete(string target)
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager is only available on Windows.");
            }

            try
            {
                if (!CredDelete(target, CredentialTypeGeneric, 0))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == ErrorNotFound)
                    {
                        return;
                    }

                    throw CreateException("delete", error);
                }
            }
            catch (DllNotFoundException ex)
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager API is unavailable.", ex);
            }
            catch (EntryPointNotFoundException ex)
            {
                throw new CredentialManagerUnavailableException("Windows Credential Manager API is unavailable.", ex);
            }
        }

        private static Exception CreateException(string operation, int error)
        {
            var innerException = new Win32Exception(error);
            if (IsUnavailableError(error))
            {
                return new CredentialManagerUnavailableException(
                    $"Windows Credential Manager is unavailable during {operation}.",
                    innerException);
            }

            return new SecretStoreException(
                $"Windows Credential Manager failed to {operation} the Redis access key.",
                innerException);
        }

        private static bool IsUnavailableError(int error)
            => error is ErrorNoSuchLogonSession or ErrorServiceDisabled or RpcServerUnavailable;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredRead(
            string target,
            int type,
            int reservedFlag,
            out IntPtr credential);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWrite(
            ref NativeCredential credential,
            int flags);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDelete(
            string target,
            int type,
            int flags);

        [DllImport("advapi32.dll", SetLastError = false)]
        private static extern void CredFree(IntPtr buffer);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NativeCredential
        {
            public uint Flags;
            public int Type;
            public string TargetName;
            public string? Comment;
            public long LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public string? TargetAlias;
            public string? UserName;
        }
    }

    private sealed class CredentialManagerUnavailableException : SecretStoreException
    {
        public CredentialManagerUnavailableException(string message)
            : base(message)
        {
        }

        public CredentialManagerUnavailableException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
