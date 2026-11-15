namespace FanControl.Hardware.Tests;

public class EcMutexLockTests
{
    private static string UniqueName() => @"Local\FanControlTest_" + Guid.NewGuid().ToString("N");

    /// <summary>Holds the named mutex on a dedicated thread until the returned handle is disposed.</summary>
    private static IDisposable HoldOnOtherThread(string name)
    {
        var acquired = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            using var m = new Mutex(false, name);
            m.WaitOne();
            acquired.Set();
            release.Wait();
            m.ReleaseMutex();
        });
        thread.Start();
        acquired.Wait();
        return new Holder(release, thread);
    }

    private sealed class Holder(ManualResetEventSlim release, Thread thread) : IDisposable
    {
        public void Dispose()
        {
            release.Set();
            thread.Join();
        }
    }

    private static bool CanAcquireOnOtherThread(string name)
    {
        bool result = false;
        var t = new Thread(() =>
        {
            using var m = new Mutex(false, name);
            result = m.WaitOne(0);
            if (result)
                m.ReleaseMutex();
        });
        t.Start();
        t.Join();
        return result;
    }

    [Fact]
    public void Acquire_HoldsAllMutexesUntilDisposed()
    {
        string a = UniqueName(), b = UniqueName();
        using var ecLock = new EcMutexLock(a, b);

        using (ecLock.Acquire(TimeSpan.FromSeconds(1)))
        {
            Assert.False(CanAcquireOnOtherThread(a));
            Assert.False(CanAcquireOnOtherThread(b));
        }

        Assert.True(CanAcquireOnOtherThread(a));
        Assert.True(CanAcquireOnOtherThread(b));
    }

    [Fact]
    public void Acquire_IsReentrantOnSameThread()
    {
        string a = UniqueName();
        using var ecLock = new EcMutexLock(a);

        using (ecLock.Acquire(TimeSpan.FromSeconds(1)))
        {
            using (ecLock.Acquire(TimeSpan.FromMilliseconds(50)))
                Assert.False(CanAcquireOnOtherThread(a));
            Assert.False(CanAcquireOnOtherThread(a));
        }

        Assert.True(CanAcquireOnOtherThread(a));
    }

    [Fact]
    public void Acquire_TimesOutWhenHeldElsewhere()
    {
        string a = UniqueName();
        using var ecLock = new EcMutexLock(a);
        using var _ = HoldOnOtherThread(a);

        Assert.Throws<TimeoutException>(() => ecLock.Acquire(TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public void Acquire_ReleasesFirstMutexWhenSecondTimesOut()
    {
        string a = UniqueName(), b = UniqueName();
        using var ecLock = new EcMutexLock(a, b);

        using (HoldOnOtherThread(b))
            Assert.Throws<TimeoutException>(() => ecLock.Acquire(TimeSpan.FromMilliseconds(50)));

        Assert.True(CanAcquireOnOtherThread(a));
    }
}
