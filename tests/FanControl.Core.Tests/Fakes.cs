namespace FanControl.Core.Tests;

/// <summary>In-memory EC. Optionally asserts that every register access happens under the lock.</summary>
internal sealed class FakeEmbeddedController : IEmbeddedController
{
    public byte[] Registers { get; } = new byte[256];
    public List<(byte Register, int Value)> Writes { get; } = [];
    public int LockDepth { get; private set; }
    public bool RequireLock { get; set; } = true;
    public bool LockTimesOut { get; set; }

    /// <summary>Called after each write; lets a test emulate a fan that follows its target.</summary>
    public Action<byte, byte>? OnWrite { get; set; }

    public IDisposable AcquireLock(TimeSpan timeout)
    {
        if (LockTimesOut)
            throw new TimeoutException("fake lock timeout");
        LockDepth++;
        return new Releaser(this);
    }

    public byte ReadByte(byte register)
    {
        CheckLock();
        return Registers[register];
    }

    public ushort ReadWord(byte register)
    {
        CheckLock();
        return (ushort)(Registers[register] | (Registers[(byte)(register + 1)] << 8));
    }

    /// <summary>Registers whose writes throw <see cref="TimeoutException"/> (simulates a busy/hung EC).</summary>
    public HashSet<byte> FailingRegisters { get; } = [];

    public void WriteByte(byte register, byte value)
    {
        CheckLock();
        if (FailingRegisters.Contains(register))
            throw new TimeoutException($"fake write timeout on register {register}");
        Registers[register] = value;
        Writes.Add((register, value));
        OnWrite?.Invoke(register, value);
    }

    public void WriteWord(byte register, ushort value)
    {
        CheckLock();
        Registers[register] = (byte)value;
        Registers[(byte)(register + 1)] = (byte)(value >> 8);
        Writes.Add((register, value));
    }

    public IEnumerable<int> WritesTo(byte register) => Writes.Where(w => w.Register == register).Select(w => w.Value);

    private void CheckLock()
    {
        if (RequireLock && LockDepth == 0)
            throw new InvalidOperationException("EC accessed without holding the lock.");
    }

    private sealed class Releaser(FakeEmbeddedController owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                owner.LockDepth--;
            }
        }
    }
}

internal sealed class FakeTemperature : ITemperatureSource
{
    public float Value { get; set; } = 40;
    public Exception? Error { get; set; }
    public string DisplayName => "Fake CPU";

    public float GetTemperature() => Error is null ? Value : throw Error;
}

internal sealed class PassThroughFilter : ITemperatureFilter
{
    public double FilterTemperature(double temperature) => temperature;
}
