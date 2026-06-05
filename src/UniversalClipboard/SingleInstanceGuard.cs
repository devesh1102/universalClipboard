using System.Threading;
using UniversalClipboard.Diagnostics;

namespace UniversalClipboard;

internal sealed class SingleInstanceGuard : IDisposable
{
    internal const string DefaultMutexName = @"Local\UniversalClipboard.TrayApp";

    private readonly Mutex _mutex;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, bool hasHandle)
    {
        _mutex = mutex;
        HasHandle = hasHandle;
    }

    public bool HasHandle { get; }

    public static SingleInstanceGuard Acquire(string mutexName = DefaultMutexName)
    {
        if (string.IsNullOrWhiteSpace(mutexName))
        {
            throw new ArgumentException("Mutex name is required.", nameof(mutexName));
        }

        try
        {
            var mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
            return new SingleInstanceGuard(mutex, createdNew);
        }
        catch (AbandonedMutexException exception) when (exception.Mutex is not null)
        {
            ApplicationLog.WriteException("Recovered abandoned single-instance mutex.", exception);
            return new SingleInstanceGuard(exception.Mutex, hasHandle: true);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (HasHandle)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
        _disposed = true;
    }
}
