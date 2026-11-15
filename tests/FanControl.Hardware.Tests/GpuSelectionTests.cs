namespace FanControl.Hardware.Tests;

public class GpuSelectionTests
{
    [Fact]
    public void PrefersNvidiaOverIntegratedRadeon()
    {
        // The user's laptop: Ryzen iGPU + RTX 3050 Laptop GPU.
        Assert.Equal(1, LhmGpuTemperatureSource.ChooseGpu(
            [("amd", "AMD Radeon(TM) Graphics"), ("nvidia", "NVIDIA GeForce RTX 3050 Laptop GPU")]));
    }

    [Fact]
    public void DiscreteAmdIsUsed_IntegratedIsNot()
    {
        Assert.Equal(1, LhmGpuTemperatureSource.ChooseGpu(
            [("amd", "AMD Radeon 680M Graphics"), ("amd", "AMD Radeon RX 6700M")]));
        Assert.Equal(-1, LhmGpuTemperatureSource.ChooseGpu([("amd", "AMD Radeon(TM) Graphics")]));
    }

    [Fact]
    public void IntelOnlyWhenArc()
    {
        Assert.Equal(-1, LhmGpuTemperatureSource.ChooseGpu([("intel", "Intel(R) UHD Graphics")]));
        Assert.Equal(0, LhmGpuTemperatureSource.ChooseGpu([("intel", "Intel(R) Arc(TM) A370M Graphics")]));
        Assert.Equal(-1, LhmGpuTemperatureSource.ChooseGpu([]));
    }
}
