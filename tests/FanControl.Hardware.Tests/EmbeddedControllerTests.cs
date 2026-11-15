namespace FanControl.Hardware.Tests;

public class EmbeddedControllerTests
{
    private static EmbeddedController Create(FakeEc fake, CountingLock? ecLock = null) =>
        new(fake, ecLock ?? new CountingLock(), statusTimeout: TimeSpan.FromMilliseconds(20));

    [Fact]
    public void ReadByte_ReturnsRegisterValue()
    {
        var fake = new FakeEc();
        fake.Registers[0x2F] = 42;

        Assert.Equal(42, Create(fake).ReadByte(0x2F));
    }

    [Fact]
    public void WriteByte_SetsRegisterValue()
    {
        var fake = new FakeEc();

        Create(fake).WriteByte(0x2D, 255);

        Assert.Equal(255, fake.Registers[0x2D]);
    }

    [Fact]
    public void ReadWord_IsLittleEndianAcrossConsecutiveRegisters()
    {
        var fake = new FakeEc();
        fake.Registers[0x10] = 0x34;
        fake.Registers[0x11] = 0x12;

        Assert.Equal(0x1234, Create(fake).ReadWord(0x10));
    }

    [Fact]
    public void WriteWord_WritesLowThenHighByte()
    {
        var fake = new FakeEc();

        Create(fake).WriteWord(0x20, 0xABCD);

        Assert.Equal(0xCD, fake.Registers[0x20]);
        Assert.Equal(0xAB, fake.Registers[0x21]);
    }

    [Fact]
    public void WordAccess_HoldsLockOnceForBothBytes()
    {
        var fake = new FakeEc();
        var ecLock = new CountingLock();
        var ec = Create(fake, ecLock);

        ec.ReadWord(0x10);
        ec.WriteWord(0x10, 1);

        Assert.Equal(2, ecLock.Acquisitions);
        Assert.False(ecLock.Held);
    }

    [Fact]
    public void ByteAccess_ReleasesLock()
    {
        var ecLock = new CountingLock();
        var ec = Create(new FakeEc(), ecLock);

        ec.ReadByte(1);
        ec.WriteByte(1, 1);

        Assert.Equal(2, ecLock.Acquisitions);
        Assert.False(ecLock.Held);
    }

    [Fact]
    public void ReadByte_ThrowsTimeoutWhenEcNeverReady_AndReleasesLock()
    {
        var fake = new FakeEc { Stuck = true };
        var ecLock = new CountingLock();

        Assert.Throws<TimeoutException>(() => Create(fake, ecLock).ReadByte(0));
        Assert.False(ecLock.Held);
    }

    [Fact]
    public void ReadByte_RetriesAfterTransientTimeout()
    {
        var fake = new FakeEc { Stuck = true };
        fake.Registers[5] = 7;
        var ec = new EmbeddedController(fake, new CountingLock(), statusTimeout: TimeSpan.FromMilliseconds(100));

        // Unstick the EC after the first attempt (100 ms) times out but well before all three do.
        using var timer = new Timer(_ => fake.Stuck = false, null, 130, Timeout.Infinite);

        Assert.Equal(7, ec.ReadByte(5));
    }

    [Fact]
    public void FullRegisterSweep_RoundTrips()
    {
        var fake = new FakeEc();
        var ec = Create(fake);

        for (int r = 0; r < 256; r++)
            ec.WriteByte((byte)r, (byte)(255 - r));
        for (int r = 0; r < 256; r++)
            Assert.Equal(255 - r, ec.ReadByte((byte)r));
    }
}
