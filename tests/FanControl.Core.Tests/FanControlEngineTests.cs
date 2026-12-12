using FanControl.Core.Configuration;

namespace FanControl.Core.Tests;

public class FanControlEngineTests
{
    private const byte CpuWrite = 45, CpuRead = 47, GpuWrite = 44, GpuRead = 46;

    private static (FanControlEngine Engine, FakeEmbeddedController Ec, FakeTemperature Temp) CreateHp()
    {
        var ec = new FakeEmbeddedController();
        // Emulate the HP EC: the read register mirrors the last written speed.
        ec.OnWrite = (reg, value) =>
        {
            if (reg == CpuWrite) ec.Registers[CpuRead] = value;
            if (reg == GpuWrite) ec.Registers[GpuRead] = value;
        };
        var temp = new FakeTemperature();
        var engine = new FanControlEngine(ConfigLoaderTests.LoadHpConfig(), ec, temp, new PassThroughFilter());
        return (engine, ec, temp);
    }

    private static FanControlConfigV2 ConfigWithRegisterWrites() => new()
    {
        CriticalTemperature = 90,
        FanConfigurations =
        [
            new() { ReadRegister = 1, WriteRegister = 2, MaxSpeedValue = 100, ResetRequired = true, FanSpeedResetValue = 255 },
        ],
        RegisterWriteConfigurations =
        [
            new() { Register = 10, Value = 0x0F, WriteMode = RegisterWriteMode.Set, WriteOccasion = RegisterWriteOccasion.OnInitialization, ResetRequired = true, ResetValue = 0 },
            new() { Register = 11, Value = 0x01, WriteMode = RegisterWriteMode.Or, WriteOccasion = RegisterWriteOccasion.OnWriteFanSpeed },
            new() { Register = 12, Value = 0xF0, WriteMode = RegisterWriteMode.And, WriteOccasion = RegisterWriteOccasion.OnInitialization, ResetRequired = true, ResetValue = 0x0F, ResetWriteMode = RegisterWriteMode.Or },
        ],
    };

    [Fact]
    public void HpConfig_AutoMode_RampsToCurveSpeed()
    {
        var (engine, ec, temp) = CreateHp();
        temp.Value = 70;
        engine.Start(readOnly: false);

        for (int i = 0; i < 5; i++)
            engine.Tick();

        // At 70 °C: CPU curve settles at 40% (next step needs 72), GPU at 60% (next needs 75).
        Assert.Equal(40, ec.Registers[CpuWrite]);
        Assert.Equal(60, ec.Registers[GpuWrite]);
        Assert.Equal([20, 40, 40, 40, 40], ec.WritesTo(CpuWrite));
        Assert.Equal(70, engine.Temperature);

        Assert.Collection(engine.Fans,
            cpu => { Assert.Equal("CPU", cpu.Name); Assert.Equal(40, cpu.TargetSpeed); Assert.Equal(40, cpu.CurrentSpeed); Assert.True(cpu.AutoControl); },
            gpu => { Assert.Equal("GPU", gpu.Name); Assert.Equal(60, gpu.TargetSpeed, 0.001f); }); // config stores 60.0000038
    }

    [Fact]
    public void FixedSpeed_IsWrittenOnNextTick()
    {
        var (engine, ec, _) = CreateHp();
        engine.Start(readOnly: false);

        engine.SetTargetSpeed(1, 75);
        engine.Tick();

        Assert.Equal(75, ec.Registers[GpuWrite]);
        Assert.False(engine.Fans[1].AutoControl);
        Assert.True(engine.Fans[0].AutoControl);
    }

    [Fact]
    public void CriticalTemperature_ForcesFullSpeed()
    {
        var (engine, ec, temp) = CreateHp();
        engine.Start(readOnly: false);
        engine.SetTargetSpeed(0, 10);
        temp.Value = 81;

        engine.Tick();

        Assert.Equal(100, ec.Registers[CpuWrite]);
        Assert.True(engine.Fans[0].CriticalMode);
    }

    [Fact]
    public void ReadOnly_NeverWritesButReportsStatus()
    {
        var (engine, ec, temp) = CreateHp();
        ec.Registers[CpuRead] = 20;
        temp.Value = 70;
        engine.Start(readOnly: true);

        engine.Tick();
        engine.Stop();

        Assert.Empty(ec.Writes);
        Assert.Equal(20, engine.Fans[0].CurrentSpeed);
    }

    [Fact]
    public void Stop_WritesResetValues()
    {
        var (engine, ec, _) = CreateHp();
        engine.Start(readOnly: false);
        engine.Tick();
        ec.Writes.Clear();

        engine.Stop();

        Assert.All(ec.WritesTo(CpuWrite), v => Assert.Equal(255, v));
        Assert.All(ec.WritesTo(GpuWrite), v => Assert.Equal(255, v));
        Assert.Equal(3, ec.WritesTo(CpuWrite).Count()); // forced reset tries 3 times
        Assert.False(engine.IsStarted);
    }

    [Fact]
    public void Stop_ResetsEvenWhenLockTimesOut()
    {
        var (engine, ec, _) = CreateHp();
        engine.Start(readOnly: false);
        ec.RequireLock = false;
        ec.LockTimesOut = true;

        engine.Stop();

        Assert.Equal(255, ec.Registers[CpuWrite]);
    }

    [Fact]
    public void SwitchingToReadOnly_ResetsOnce_AndBackReinitializes()
    {
        var ec = new FakeEmbeddedController();
        var engine = new FanControlEngine(ConfigWithRegisterWrites(), ec, new FakeTemperature(), new PassThroughFilter());
        engine.Start(readOnly: false);
        ec.Writes.Clear();

        engine.SetReadOnly(true);
        Assert.Equal([255], ec.WritesTo(2));
        Assert.Equal([0], ec.WritesTo(10));

        ec.Writes.Clear();
        engine.SetReadOnly(false);
        Assert.Equal([0x0F], ec.WritesTo(10));
    }

    [Fact]
    public void RegisterWrites_AppliedOnInitAndPerOccasion()
    {
        var ec = new FakeEmbeddedController();
        ec.Registers[11] = 0x80;
        ec.Registers[12] = 0x3C;
        var engine = new FanControlEngine(ConfigWithRegisterWrites(), ec, new FakeTemperature(), new PassThroughFilter());

        engine.Start(readOnly: false);
        Assert.Equal(0x0F, ec.Registers[10]); // Set
        Assert.Equal(0x81, ec.Registers[11]); // Or
        Assert.Equal(0x30, ec.Registers[12]); // And

        // Keep the fan's read value on target so no re-init is triggered.
        ec.OnWrite = (reg, value) => { if (reg == 2) ec.Registers[1] = value; };
        engine.Tick();
        ec.Writes.Clear();
        engine.Tick();

        Assert.Empty(ec.WritesTo(10)); // OnInitialization only
        Assert.Equal([0x81], ec.WritesTo(11)); // OnWriteFanSpeed every tick
    }

    [Fact]
    public void RegisterWrites_ReappliedWhenFanSpeedDriftsMoreThan15Percent()
    {
        var ec = new FakeEmbeddedController();
        var engine = new FanControlEngine(ConfigWithRegisterWrites(), ec, new FakeTemperature(), new PassThroughFilter());
        engine.Start(readOnly: false);
        engine.SetTargetSpeed(0, 50);
        ec.OnWrite = (reg, value) => { if (reg == 2) ec.Registers[1] = value; };
        engine.Tick();
        ec.Writes.Clear();

        ec.Registers[1] = 0; // EC lost its state (e.g. after resume)
        engine.Tick();

        Assert.Equal([0x0F], ec.WritesTo(10));
    }

    [Fact]
    public void Reset_RestoresRegisterWritesWithResetMode()
    {
        var ec = new FakeEmbeddedController();
        ec.Registers[12] = 0xF0;
        var engine = new FanControlEngine(ConfigWithRegisterWrites(), ec, new FakeTemperature(), new PassThroughFilter());
        engine.Start(readOnly: false);

        engine.Stop();

        Assert.Equal(0, ec.Registers[10]);
        Assert.Equal(0xFF, ec.Registers[12]); // 0xF0 | 0x0F
    }

    [Fact]
    public void TemperatureFailure_HandsFansBackToFirmware_ThenRecovers()
    {
        var (engine, ec, temp) = CreateHp();
        temp.Value = 70;
        engine.Start(readOnly: false);
        engine.Tick();

        temp.Error = new InvalidOperationException("sensor gone");
        Assert.Throws<InvalidOperationException>(engine.Tick);
        Assert.True(engine.FailSafeActive);
        Assert.Equal(255, ec.Registers[CpuWrite]);
        Assert.Equal(255, ec.Registers[GpuWrite]);

        // Repeated failures don't keep re-writing the reset values.
        ec.Writes.Clear();
        Assert.Throws<InvalidOperationException>(engine.Tick);
        Assert.Empty(ec.Writes);

        temp.Error = null;
        engine.Tick();
        Assert.False(engine.FailSafeActive);
        Assert.Equal(40, ec.Registers[CpuWrite]); // curve continues from its 20% step
    }

    [Fact]
    public void FailSafe_RetriesHandBackUntilItSucceeds()
    {
        var (engine, ec, temp) = CreateHp();
        temp.Value = 70;
        engine.Start(readOnly: false);
        engine.Tick();

        temp.Error = new InvalidOperationException("sensor gone");
        ec.FailingRegisters.Add(CpuWrite);
        var ex = Assert.Throws<InvalidOperationException>(engine.Tick);
        Assert.Contains("also failed", ex.Message);
        Assert.False(engine.FailSafeActive); // not reported as handed back
        Assert.Equal(255, ec.Registers[GpuWrite]); // other fan still reset despite the CPU failure

        ec.FailingRegisters.Clear();
        Assert.Throws<InvalidOperationException>(engine.Tick); // still no temperature: retry hand-back
        Assert.True(engine.FailSafeActive);
        Assert.Equal(255, ec.Registers[CpuWrite]);
    }

    [Fact]
    public void Stop_OneFailingFanDoesNotBlockOthers_AndResetCanBeRetried()
    {
        var (engine, ec, _) = CreateHp();
        engine.Start(readOnly: false);
        engine.Tick();
        ec.FailingRegisters.Add(CpuWrite);

        Assert.Throws<AggregateException>(engine.Stop);
        Assert.True(engine.ResetPending);
        Assert.Equal(255, ec.Registers[GpuWrite]);
        Assert.NotEqual(255, ec.Registers[CpuWrite]);

        ec.FailingRegisters.Clear();
        engine.ForceReset();
        Assert.False(engine.ResetPending);
        Assert.Equal(255, ec.Registers[CpuWrite]);
    }

    [Fact]
    public void ForcedReset_SucceedsIfAnyAttemptIsClean()
    {
        var (engine, ec, _) = CreateHp();
        engine.Start(readOnly: false);

        // Attempt 1: the CPU write fails; the GPU write (which follows it) then "unsticks" the EC,
        // so attempts 2 and 3 are clean.
        ec.FailingRegisters.Add(CpuWrite);
        ec.OnWrite = (reg, _) => { if (reg == GpuWrite) ec.FailingRegisters.Clear(); };

        engine.Stop();

        Assert.False(engine.ResetPending);
        Assert.Equal(255, ec.Registers[CpuWrite]);
    }

    [Fact]
    public void NonFiniteTemperature_TriggersFailSafe()
    {
        var (engine, ec, temp) = CreateHp();
        engine.Start(readOnly: false);
        temp.Value = float.NaN;

        Assert.Throws<InvalidDataException>(engine.Tick);
        Assert.Equal(255, ec.Registers[CpuWrite]);
    }

    [Fact]
    public void RestartAfterStop_ReappliesInitWrites()
    {
        var ec = new FakeEmbeddedController();
        var engine = new FanControlEngine(ConfigWithRegisterWrites(), ec, new FakeTemperature(), new PassThroughFilter());
        engine.Start(readOnly: false);
        engine.Stop();
        ec.Registers[10] = 0;

        engine.Start(readOnly: false);

        Assert.Equal(0x0F, ec.Registers[10]);
    }

    [Fact]
    public void Tick_BeforeStart_Throws()
    {
        var (engine, _, _) = CreateHp();

        Assert.Throws<InvalidOperationException>(engine.Tick);
    }

    [Fact]
    public void AllEcAccess_HappensUnderLock()
    {
        // FakeEmbeddedController.RequireLock (default true) throws on unlocked access.
        var ec = new FakeEmbeddedController();
        var engine = new FanControlEngine(ConfigWithRegisterWrites(), ec, new FakeTemperature(), new PassThroughFilter());

        engine.Start(readOnly: false);
        engine.Tick();
        engine.SetReadOnly(true);
        engine.SetReadOnly(false);
        engine.Stop();

        Assert.Equal(0, ec.LockDepth);
    }
}
