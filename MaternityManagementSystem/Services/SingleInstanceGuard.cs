using System;
using System.Threading;

namespace MaternityManagementSystem.Services;

internal sealed class SingleInstanceGuard : IDisposable
{
    internal const string MutexName = @"Local\Goldi.MaternityManagementSystem";

    private readonly Mutex _mutex;
    private bool _ownsMutex;

    internal SingleInstanceGuard(string mutexName)
    {
        _mutex = new Mutex(initiallyOwned: false, mutexName);

        try
        {
            try
            {
                _ownsMutex = _mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                // The previous process exited without releasing the mutex.
                // WaitOne grants ownership to this process in that case.
                _ownsMutex = true;
            }
        }
        catch
        {
            _mutex.Dispose();
            throw;
        }
    }

    internal bool IsFirstInstance => _ownsMutex;

    public void Dispose()
    {
        try
        {
            if (_ownsMutex)
            {
                _ownsMutex = false;
                _mutex.ReleaseMutex();
            }
        }
        finally
        {
            _mutex.Dispose();
        }
    }
}
