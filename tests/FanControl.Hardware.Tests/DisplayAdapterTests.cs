namespace FanControl.Hardware.Tests;

public class DisplayAdapterTests
{
    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_25A2&SUBSYS_88EB103C&REV_A1", "nvidia")]
    [InlineData(@"PCI\VEN_1002&DEV_1638&SUBSYS_88EB103C&REV_C5", "amd")]
    [InlineData(@"PCI\ven_8086&dev_9a49", "intel")]
    [InlineData(@"PCI\VEN_1234&DEV_1111", "")]
    [InlineData(@"ROOT\BasicDisplay", "")]
    [InlineData(@"PCI\VEN_10", "")]
    [InlineData(null, "")]
    public void VendorFromHardwareId(string? hardwareId, string expected) =>
        Assert.Equal(expected, DisplayAdapters.VendorKind(hardwareId));

    [Fact]
    public void PowerStateIsTheSecondField()
    {
        // CM_POWER_DATA: PD_Size, PD_MostRecentPowerState, ...
        byte[] d3 = [56, 0, 0, 0, 4, 0, 0, 0, 0xFF, 0, 0, 0];
        byte[] d0 = [56, 0, 0, 0, 1, 0, 0, 0];
        Assert.Equal(DevicePowerState.D3, DisplayAdapters.ParsePowerState(d3));
        Assert.Equal(DevicePowerState.D0, DisplayAdapters.ParsePowerState(d0));
        Assert.Equal(DevicePowerState.Unknown, DisplayAdapters.ParsePowerState([56, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal(DevicePowerState.Unknown, DisplayAdapters.ParsePowerState([1, 2, 3]));
        Assert.Equal(DevicePowerState.Unknown, DisplayAdapters.ParsePowerState(null));
    }

    [Theory]
    [InlineData(DevicePowerState.D0, true)]
    [InlineData(DevicePowerState.Unknown, true)]
    [InlineData(DevicePowerState.D3, false)]
    [InlineData(DevicePowerState.D2, false)]
    public void OnlyReadsAPoweredGpu(DevicePowerState state, bool active) =>
        Assert.Equal(active, DiscreteGpuMonitor.IsActive(state));

    [Fact]
    public void EnumerateDoesNotThrow()
    {
        // Real SetupAPI call; no admin needed. Every machine running the tests has some display adapter.
        var adapters = DisplayAdapters.Enumerate();
        Assert.All(adapters, a => Assert.False(string.IsNullOrWhiteSpace(a.Name)));
    }
}
