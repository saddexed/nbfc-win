using System.Diagnostics;

namespace FanControl.Hardware;

/// <summary>
/// ACPI embedded controller protocol (ACPI spec, "Embedded Controller Interface"):
/// RD_EC (0x80) / WR_EC (0x81) over the command port 0x66 and data port 0x62,
/// gated by the IBF/OBF status bits. Word access is little-endian over two
/// consecutive registers, matching NBFC's ReadWriteWords behaviour.
/// </summary>
public sealed class EmbeddedController : Core.IEmbeddedController
{
    public const ushort DataPort = 0x62;
    public const ushort CommandPort = 0x66;

    internal const byte ReadCommand = 0x80;
    internal const byte WriteCommand = 0x81;
    internal const byte OutputBufferFull = 0x01;
    internal const byte InputBufferFull = 0x02;

    // Windows' ACPI EC driver shares the EC without any lock we can take; it occasionally consumes
    // our response byte, so a whole transaction may need restarting a few times.
    private const int MaxAttempts = 5;

    private readonly IEcPortIo _io;
    private readonly IEcLock _lock;
    private readonly TimeSpan _statusTimeout;
    private readonly TimeSpan _lockTimeout;

    public EmbeddedController(IEcPortIo io, IEcLock ecLock, TimeSpan? statusTimeout = null, TimeSpan? lockTimeout = null)
    {
        _io = io;
        _lock = ecLock;
        _statusTimeout = statusTimeout ?? TimeSpan.FromMilliseconds(100);
        _lockTimeout = lockTimeout ?? TimeSpan.FromMilliseconds(500);
    }

    /// <summary>Holds the EC lock across several operations. Re-entrant (named mutexes are).</summary>
    public IDisposable AcquireLock(TimeSpan timeout) => _lock.Acquire(timeout);

    public byte ReadByte(byte register)
    {
        using (_lock.Acquire(_lockTimeout))
            return WithRetry(() => ReadByteUnlocked(register));
    }

    public ushort ReadWord(byte register)
    {
        using (_lock.Acquire(_lockTimeout))
        {
            byte lo = WithRetry(() => ReadByteUnlocked(register));
            byte hi = WithRetry(() => ReadByteUnlocked(unchecked((byte)(register + 1))));
            return (ushort)(lo | (hi << 8));
        }
    }

    public void WriteByte(byte register, byte value)
    {
        using (_lock.Acquire(_lockTimeout))
            WithRetry(() => { WriteByteUnlocked(register, value); return 0; });
    }

    public void WriteWord(byte register, ushort value)
    {
        using (_lock.Acquire(_lockTimeout))
        {
            WithRetry(() => { WriteByteUnlocked(register, (byte)value); return 0; });
            WithRetry(() => { WriteByteUnlocked(unchecked((byte)(register + 1)), (byte)(value >> 8)); return 0; });
        }
    }

    private byte ReadByteUnlocked(byte register)
    {
        WaitForInputEmpty();
        _io.WritePort(CommandPort, ReadCommand);
        WaitForInputEmpty();
        _io.WritePort(DataPort, register);
        WaitForOutputFull();
        return _io.ReadPort(DataPort);
    }

    private void WriteByteUnlocked(byte register, byte value)
    {
        WaitForInputEmpty();
        _io.WritePort(CommandPort, WriteCommand);
        WaitForInputEmpty();
        _io.WritePort(DataPort, register);
        WaitForInputEmpty();
        _io.WritePort(DataPort, value);
        WaitForInputEmpty();
    }

    private void WaitForInputEmpty() => WaitForStatus(InputBufferFull, expectSet: false);

    private void WaitForOutputFull() => WaitForStatus(OutputBufferFull, expectSet: true);

    private void WaitForStatus(byte mask, bool expectSet)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(_statusTimeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            bool isSet = (_io.ReadPort(CommandPort) & mask) != 0;
            if (isSet == expectSet)
                return;
            if (Stopwatch.GetTimestamp() > deadline)
                throw new TimeoutException($"EC status bit 0x{mask:X2} did not become {(expectSet ? "set" : "clear")} within {_statusTimeout.TotalMilliseconds} ms.");
            Thread.SpinWait(50);
        }
    }

    private static T WithRetry<T>(Func<T> operation)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return operation();
            }
            catch (TimeoutException) when (attempt < MaxAttempts)
            {
            }
        }
    }
}
