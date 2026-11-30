using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace WinNtf.App;

public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\win-ntf";
    private readonly Mutex _mutex;
    private bool _disposed;

    public SingleInstanceGuard(string? instanceKey = null)
    {
        var mutexName = string.IsNullOrWhiteSpace(instanceKey)
            ? MutexName
            : $@"Local\win-ntf-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instanceKey)))}";
        _mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
        IsPrimaryInstance = createdNew;
    }

    public bool IsPrimaryInstance { get; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (IsPrimaryInstance)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
        _disposed = true;
    }
}
