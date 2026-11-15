using FanControl.Ipc;

namespace FanControl.Service.Tests;

public class FanControlHostTests
{
    private const byte CpuWrite = 45, GpuWrite = 44;

    [Fact]
    public void FirstRun_ImportsNbfcSettings_AndStartsControl()
    {
        using var env = new TestEnvironment();
        env.WriteNbfcSettings(SettingsTests.NbfcSettingsXml);
        using var host = env.CreateHost();

        host.Initialize();
        host.Tick();

        var status = host.GetStatus();
        Assert.True(status.Enabled);
        Assert.Equal(TestEnvironment.HpConfigId, status.ConfigId);
        Assert.Equal(55.5f, status.Fans[1].RequestedSpeed);
        Assert.Equal(56, env.Hardware.Ec.Registers[GpuWrite]); // 55.5% of 0-100 rounds to 56
        Assert.True(File.Exists(env.Paths.SettingsFile));
    }

    [Fact]
    public void FirstRun_CopiesImportedNbfcConfig_ToUserDirectory()
    {
        using var env = new TestEnvironment();
        env.WriteNbfcSettings(SettingsTests.NbfcSettingsXml);
        string userCopy = Path.Combine(env.UserConfigDir, TestEnvironment.HpConfigId + ".xml");

        using (env.CreateHost()) { }

        Assert.Equal(File.ReadAllText(Path.Combine(env.ConfigDir, TestEnvironment.HpConfigId + ".xml")), File.ReadAllText(userCopy));

        // NBFC uninstalled: the config is still found after a restart.
        Directory.Delete(env.ConfigDir, recursive: true);
        using var host = env.CreateHost();
        host.Initialize();
        host.Tick();
        Assert.True(host.GetStatus().Enabled);
        Assert.Null(host.GetStatus().LastError);
    }

    [Fact]
    public void ExistingSettings_DoNotCopyConfigs()
    {
        using var env = new TestEnvironment();
        using (var first = env.CreateHost()) { } // no NBFC settings: nothing imported
        env.WriteNbfcSettings(SettingsTests.NbfcSettingsXml);

        using (env.CreateHost()) { } // settings.json exists now, so NBFC isn't re-imported

        Assert.False(Directory.Exists(env.UserConfigDir));
    }

    [Fact]
    public void NoSettings_StaysIdleWithError()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();

        host.Initialize();

        var status = host.GetStatus();
        Assert.False(status.Enabled);
        Assert.Equal("No config selected.", status.LastError);
    }

    [Fact]
    public void SetSpeed_AppliesImmediately_AndPersists()
    {
        using var env = new TestEnvironment();
        using (var host = env.CreateHost())
        {
            host.SelectConfig(TestEnvironment.HpConfigId);
            host.SetSpeed(0, 35);
            Assert.Equal(35, env.Hardware.Ec.Registers[CpuWrite]);
        }

        using var reloaded = env.CreateHost();
        reloaded.Initialize();
        Assert.Equal(35f, reloaded.GetStatus().Fans[0].RequestedSpeed);
    }

    [Fact]
    public void SetSpeed_AllFans()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);

        host.SetSpeed(null, 80);

        Assert.Equal(80, env.Hardware.Ec.Registers[CpuWrite]);
        Assert.Equal(80, env.Hardware.Ec.Registers[GpuWrite]);
    }

    [Theory]
    [InlineData(2, 50f)]
    [InlineData(-1, 50f)]
    [InlineData(0, 100.5f)]
    [InlineData(0, -1f)]
    public void SetSpeed_RejectsInvalidArguments(int fan, float speed)
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);

        Assert.Throws<ArgumentException>(() => host.SetSpeed(fan, speed));
    }

    [Fact]
    public void Stop_HandsFansToBios_AndPersistsDisabled()
    {
        using var env = new TestEnvironment();
        using (var host = env.CreateHost())
        {
            host.SelectConfig(TestEnvironment.HpConfigId);
            host.Tick();
            host.Stop();

            Assert.Equal(255, env.Hardware.Ec.Registers[CpuWrite]);
            Assert.False(host.GetStatus().Enabled);
        }

        using var reloaded = env.CreateHost();
        reloaded.Initialize();
        Assert.False(reloaded.GetStatus().Enabled);
        Assert.Null(reloaded.GetStatus().LastError);
    }

    [Fact]
    public void Dispose_ResetsFans_ButKeepsEnabled()
    {
        using var env = new TestEnvironment();
        using (var host = env.CreateHost())
        {
            host.SelectConfig(TestEnvironment.HpConfigId);
            host.Tick();
        }

        Assert.Equal(255, env.Hardware.Ec.Registers[CpuWrite]);
        using var reloaded = env.CreateHost();
        reloaded.Initialize();
        Assert.True(reloaded.GetStatus().Enabled);
    }

    [Fact]
    public void SuspendResume_ResetsThenResumesControl()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        host.SetSpeed(0, 30);

        host.Suspend();
        Assert.Equal(255, env.Hardware.Ec.Registers[CpuWrite]);
        Assert.True(host.GetStatus().Suspended);

        env.Hardware.Ec.Registers[CpuWrite] = 0;
        host.Tick(); // ignored while suspended
        Assert.Equal(0, env.Hardware.Ec.Registers[CpuWrite]);

        host.Resume();
        host.Tick();
        Assert.Equal(30, env.Hardware.Ec.Registers[CpuWrite]);
        Assert.False(host.GetStatus().Suspended);
    }

    [Fact]
    public void ReadOnly_StopsWritingAndResets()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        host.SetSpeed(0, 30);

        host.SetReadOnly(true);
        Assert.Equal(255, env.Hardware.Ec.Registers[CpuWrite]);

        host.SetSpeed(0, 60);
        Assert.Equal(255, env.Hardware.Ec.Registers[CpuWrite]);
        Assert.True(host.GetStatus().ReadOnly);
    }

    [Fact]
    public void HardwareFailure_ReportedAsError()
    {
        using var env = new TestEnvironment();
        env.Hardware.OpenError = new Hardware.PawnIoException("PawnIO missing");
        env.WriteNbfcSettings(SettingsTests.NbfcSettingsXml);
        using var host = env.CreateHost();

        host.Initialize();

        Assert.False(host.GetStatus().Enabled);
        Assert.Equal("PawnIO missing", host.GetStatus().LastError);
    }

    [Fact]
    public void HardwareFailureAtBoot_RetriesUntilAvailable()
    {
        using var env = new TestEnvironment();
        env.Hardware.OpenError = new Hardware.PawnIoException("PawnIO not ready");
        env.WriteNbfcSettings(SettingsTests.NbfcSettingsXml);
        using var host = env.CreateHost();
        host.StartRetryInterval = TimeSpan.Zero;

        host.Initialize();
        Assert.False(host.Tick()); // still failing, reported to the loop
        Assert.False(host.GetStatus().Enabled);

        env.Hardware.OpenError = null;
        Assert.True(host.Tick());
        Assert.True(host.GetStatus().Enabled);
        Assert.Null(host.GetStatus().LastError);
    }

    [Fact]
    public void FailedHandBack_IsRetriedOnTick()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        host.SetSpeed(0, 30);
        env.Hardware.Ec.FailingRegister = CpuWrite;

        host.Stop(); // reset of the CPU fan fails; must not throw to the caller
        Assert.Contains("BIOS", host.GetStatus().LastError);
        Assert.Equal(30, env.Hardware.Ec.Registers[CpuWrite]);
        Assert.False(host.Tick());

        env.Hardware.Ec.FailingRegister = -1;
        Assert.True(host.Tick());
        Assert.Equal(255, env.Hardware.Ec.Registers[CpuWrite]);
    }

    [Fact]
    public void AfterDispose_CommandsAreRejected_AndTicksDoNothing()
    {
        using var env = new TestEnvironment();
        var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        host.Dispose();
        env.Hardware.Ec.Registers[CpuWrite] = 0;

        Assert.Throws<InvalidOperationException>(host.Start);
        Assert.Throws<InvalidOperationException>(() => host.SetSpeed(0, 50));
        Assert.Throws<InvalidOperationException>(() => host.SelectConfig(TestEnvironment.HpConfigId));
        host.Tick();
        host.Resume();
        Assert.Equal(0, env.Hardware.Ec.Registers[CpuWrite]);
    }

    [Fact]
    public void SelectConfig_Unknown_Throws()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();

        Assert.Throws<ArgumentException>(() => host.SelectConfig("Nope"));
    }

    [Fact]
    public void Dispatcher_MapsCommandsAndErrors()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();

        var bad = IpcDispatcher.Handle(host, new IpcRequest("bogus"));
        Assert.False(bad.Ok);

        var noConfig = IpcDispatcher.Handle(host, new IpcRequest(Commands.Start));
        Assert.False(noConfig.Ok);
        Assert.Contains("No config", noConfig.Error);

        var list = IpcDispatcher.Handle(host, new IpcRequest(Commands.ListConfigs));
        Assert.Equal([TestEnvironment.HpConfigId], list.Configs!);

        var set = IpcDispatcher.Handle(host, new IpcRequest(Commands.SetConfig, ConfigId: TestEnvironment.HpConfigId));
        Assert.True(set.Ok);
        Assert.True(set.Status!.Enabled);

        var missingArg = IpcDispatcher.Handle(host, new IpcRequest(Commands.SetSpeed, Fan: 0));
        Assert.False(missingArg.Ok);
    }

    [Fact]
    public void Status_ReadsGpu_OnlyWhenAsked()
    {
        using var env = new TestEnvironment();
        env.Hardware.Gpu = new GpuInfo("NVIDIA GeForce RTX 3050 Laptop GPU", Active: false, Temperature: null);
        using var host = env.CreateHost();

        Assert.Null(IpcDispatcher.Handle(host, new IpcRequest(Commands.Status)).Status!.Gpu);
        Assert.Equal(0, env.Hardware.GpuReads);

        var gpu = IpcDispatcher.Handle(host, new IpcRequest(Commands.Status, Gpu: true)).Status!.Gpu;
        Assert.NotNull(gpu);
        Assert.False(gpu.Active);
        Assert.Equal(1, env.Hardware.GpuReads);
    }
}
