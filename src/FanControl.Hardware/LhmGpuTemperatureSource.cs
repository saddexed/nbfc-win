using LibreHardwareMonitor.Hardware;

namespace FanControl.Hardware;

/// <summary>
/// Discrete GPU temperature via LibreHardwareMonitorLib. Integrated GPUs are skipped: they sit on the
/// CPU die, so their temperature is just another CPU reading.
/// Caveat: polling a sleeping Optimus/hybrid dGPU can wake it, so this is meant for short diagnostic
/// sessions (EC Sensor Finder), not the always-on service.
/// </summary>
public sealed class LhmGpuTemperatureSource : IDisposable
{
    private readonly Computer _computer;
    private readonly IHardware _gpu;

    private LhmGpuTemperatureSource(Computer computer, IHardware gpu)
    {
        _computer = computer;
        _gpu = gpu;
        DisplayName = gpu.Name;
    }

    public string DisplayName { get; }

    /// <summary>Opens the preferred discrete GPU, or returns null if there is none.</summary>
    public static LhmGpuTemperatureSource? TryOpen()
    {
        var computer = new Computer { IsGpuEnabled = true };
        try
        {
            computer.Open();
            var gpus = computer.Hardware.ToArray();
            int index = ChooseGpu(gpus.Select(g => (Kind(g.HardwareType), g.Name)).ToArray());
            if (index >= 0)
                return new LhmGpuTemperatureSource(computer, gpus[index]);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            // No usable GPU library; carry on without a GPU reference.
        }
        computer.Close();
        return null;
    }

    /// <summary>Current core temperature, or null while the GPU is asleep or not reporting.</summary>
    public double? GetTemperature()
    {
        _gpu.Update();
        var sensors = _gpu.Sensors.Where(s => s.SensorType == SensorType.Temperature).ToArray();
        var sensor = sensors.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                     ?? sensors.FirstOrDefault();
        return sensor?.Value is { } v && v > 0 && !float.IsNaN(v) ? v : null;
    }

    public void Dispose() => _computer.Close();

    private static string Kind(HardwareType type) => type switch
    {
        HardwareType.GpuNvidia => "nvidia",
        HardwareType.GpuAmd => "amd",
        HardwareType.GpuIntel => "intel",
        _ => "",
    };

    /// <summary>
    /// Index of the GPU to use: NVIDIA first, then a discrete AMD card, then Intel Arc; -1 if only
    /// integrated graphics (e.g. "AMD Radeon(TM) Graphics", "Intel(R) UHD Graphics") are present.
    /// </summary>
    internal static int ChooseGpu(IReadOnlyList<(string Kind, string Name)> gpus)
    {
        int Rank((string Kind, string Name) g) => g.Kind switch
        {
            "nvidia" => 0,
            "amd" when !g.Name.TrimEnd().EndsWith("Graphics", StringComparison.OrdinalIgnoreCase) => 1,
            "intel" when g.Name.Contains("Arc", StringComparison.OrdinalIgnoreCase) => 2,
            _ => int.MaxValue,
        };

        int best = -1;
        for (int i = 0; i < gpus.Count; i++)
            if (Rank(gpus[i]) != int.MaxValue && (best < 0 || Rank(gpus[i]) < Rank(gpus[best])))
                best = i;
        return best;
    }
}
