namespace FanControl.Hardware;

/// <summary>Raw byte access to the ACPI embedded controller I/O ports.</summary>
public interface IEcPortIo
{
    byte ReadPort(ushort port);
    void WritePort(ushort port, byte value);
}

/// <summary>Cross-process lock guarding a complete EC transaction.</summary>
public interface IEcLock
{
    /// <summary>Acquires the lock or throws <see cref="TimeoutException"/>.</summary>
    IDisposable Acquire(TimeSpan timeout);
}
