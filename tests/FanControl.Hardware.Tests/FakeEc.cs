using System.Diagnostics;
using FanControl.Hardware;

namespace FanControl.Hardware.Tests;

/// <summary>
/// Simulated ACPI EC that enforces the RD_EC/WR_EC handshake. Any protocol
/// violation (writing while IBF is set, reading data without OBF, unexpected
/// byte) throws, so a test fails loudly instead of passing on garbage.
/// </summary>
internal sealed class FakeEc : IEcPortIo
{
    private enum State { Idle, ReadAddress, WriteAddress, WriteValue }

    public byte[] Registers { get; } = new byte[256];

    /// <summary>Status reads that report IBF busy after each host write.</summary>
    public int BusyStatusReads { get; init; } = 2;

    private volatile bool _stuck;
    private long _unstickAt = long.MaxValue;

    /// <summary>While true, the EC reports IBF busy (simulates a hung EC), until <see cref="UnstickAfter"/>'s deadline.</summary>
    public bool Stuck
    {
        get => _stuck && Stopwatch.GetTimestamp() < Volatile.Read(ref _unstickAt);
        set => _stuck = value;
    }

    // Checked on the caller's thread: a timer callback can be delayed past every retry on a busy CI runner.
    public void UnstickAfter(TimeSpan delay) =>
        Volatile.Write(ref _unstickAt, Stopwatch.GetTimestamp() + (long)(delay.TotalSeconds * Stopwatch.Frequency));

    private State _state;
    private int _busyRemaining;
    private bool _obf;
    private byte _output;
    private byte _writeAddress;

    public byte ReadPort(ushort port)
    {
        switch (port)
        {
            case EmbeddedController.CommandPort:
                return ReadStatus();
            case EmbeddedController.DataPort:
                if (!_obf)
                    throw new InvalidOperationException("Data port read while OBF clear.");
                _obf = false;
                return _output;
            default:
                throw new InvalidOperationException($"Unexpected port 0x{port:X}.");
        }
    }

    public void WritePort(ushort port, byte value)
    {
        if (_busyRemaining > 0 || Stuck)
            throw new InvalidOperationException($"Write to 0x{port:X} while IBF set.");

        if (port == EmbeddedController.CommandPort)
        {
            _state = value switch
            {
                EmbeddedController.ReadCommand => State.ReadAddress,
                EmbeddedController.WriteCommand => State.WriteAddress,
                _ => throw new InvalidOperationException($"Unknown EC command 0x{value:X2}."),
            };
        }
        else if (port == EmbeddedController.DataPort)
        {
            switch (_state)
            {
                case State.ReadAddress:
                    _output = Registers[value];
                    _obf = true;
                    _state = State.Idle;
                    break;
                case State.WriteAddress:
                    _writeAddress = value;
                    _state = State.WriteValue;
                    break;
                case State.WriteValue:
                    Registers[_writeAddress] = value;
                    _state = State.Idle;
                    break;
                default:
                    throw new InvalidOperationException("Data byte written with no command pending.");
            }
        }
        else
        {
            throw new InvalidOperationException($"Unexpected port 0x{port:X}.");
        }

        _busyRemaining = BusyStatusReads;
    }

    private byte ReadStatus()
    {
        if (Stuck)
            return EmbeddedController.InputBufferFull;
        if (_busyRemaining > 0)
        {
            _busyRemaining--;
            return EmbeddedController.InputBufferFull;
        }
        return _obf ? EmbeddedController.OutputBufferFull : (byte)0;
    }
}

internal sealed class CountingLock : IEcLock
{
    public int Acquisitions { get; private set; }
    public int Depth { get; private set; }
    public bool Held => Depth > 0;

    public IDisposable Acquire(TimeSpan timeout)
    {
        Depth++;
        Acquisitions++;
        return new Releaser(this);
    }

    private sealed class Releaser(CountingLock owner) : IDisposable
    {
        public void Dispose() => owner.Depth--;
    }
}
