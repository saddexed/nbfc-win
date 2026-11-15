namespace FanControl.Hardware;

/// <summary>
/// Holds the global mutexes other hardware tools use around EC access:
/// <c>Access_EC</c> (PawnIO / LibreHardwareMonitor / FanControl convention) and
/// <c>Access_ISABUS.HTP.Method</c> (OpenHardwareMonitor's ISA bus mutex, used by NBFC).
/// Taking both prevents our port I/O from interleaving with another tool's transaction.
/// </summary>
public sealed class EcMutexLock : IEcLock, IDisposable
{
    public const string EcMutexName = @"Global\Access_EC";
    public const string IsaBusMutexName = @"Global\Access_ISABUS.HTP.Method";

    private readonly Mutex[] _mutexes;

    public EcMutexLock() : this(EcMutexName, IsaBusMutexName) { }

    internal EcMutexLock(params string[] names)
    {
        var opened = new List<Mutex>(names.Length);
        try
        {
            foreach (var name in names)
                opened.Add(OpenOrCreate(name));
        }
        catch
        {
            foreach (var mutex in opened)
                mutex.Dispose();
            throw;
        }
        _mutexes = opened.ToArray();
    }

    public IDisposable Acquire(TimeSpan timeout)
    {
        int acquired = 0;
        try
        {
            foreach (var mutex in _mutexes)
            {
                if (!WaitOne(mutex, timeout))
                    throw new TimeoutException("Timed out waiting for the EC lock (another tool is holding it).");
                acquired++;
            }
            return new Releaser(_mutexes);
        }
        catch
        {
            for (int i = acquired - 1; i >= 0; i--)
                _mutexes[i].ReleaseMutex();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var mutex in _mutexes)
            mutex.Dispose();
    }

    private static bool WaitOne(Mutex mutex, TimeSpan timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            // Previous owner died mid-transaction; we now own the mutex.
            return true;
        }
    }

    private static Mutex OpenOrCreate(string name)
    {
        try
        {
            return new Mutex(false, name);
        }
        catch (UnauthorizedAccessException)
        {
            // Created by another process with a restrictive DACL; open with the rights we need.
            return Mutex.OpenExisting(name);
        }
    }

    private sealed class Releaser(Mutex[] mutexes) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            for (int i = mutexes.Length - 1; i >= 0; i--)
                mutexes[i].ReleaseMutex();
        }
    }
}
