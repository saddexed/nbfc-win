using FanControl.Core;
using LibreHardwareMonitor.Hardware;

namespace FanControl.Hardware;

/// <summary>
/// CPU temperature via LibreHardwareMonitorLib (0.9.6+, which uses the signed PawnIO driver
/// rather than WinRing0). Supports Ryzen 5000 (Zen 3) via the AMDFamily17 module.
/// </summary>
public sealed class LhmCpuTemperatureSource : ITemperatureSource, IDisposable
{
    // Most-preferred first. Ryzen exposes "Core (Tctl/Tdie)"; Intel exposes "CPU Package".
    private static readonly string[] PreferredSensorNames =
    [
        "Core (Tctl/Tdie)",
        "CPU Package",
        "Package",
        "Core (Tctl)",
        "Core (Tdie)",
        "Core Max",
        "Core Average",
    ];

    private readonly Computer _computer;
    private readonly IHardware _cpu;
    private readonly ISensor _sensor;

    public LhmCpuTemperatureSource()
    {
        _computer = new Computer { IsCpuEnabled = true };
        try
        {
            _computer.Open();
            _cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu)
                ?? throw new InvalidOperationException("LibreHardwareMonitor found no CPU.");
            _cpu.Update();

            var temps = _cpu.Sensors.Where(s => s.SensorType == SensorType.Temperature).ToArray();
            int index = ChooseSensor(temps.Select(s => s.Name).ToArray());
            if (index < 0)
                throw new InvalidOperationException($"No CPU temperature sensor found on {_cpu.Name}. Is PawnIO installed?");
            _sensor = temps[index];
            DisplayName = $"{_cpu.Name} - {_sensor.Name}";
        }
        catch
        {
            _computer.Close();
            throw;
        }
    }

    public string DisplayName { get; }

    public float GetTemperature()
    {
        _cpu.Update();
        return _sensor.Value ?? float.NaN;
    }

    public void Dispose() => _computer.Close();

    /// <summary>Index of the preferred temperature sensor, the first sensor as a fallback, or -1 if none.</summary>
    internal static int ChooseSensor(IReadOnlyList<string> names)
    {
        foreach (var preferred in PreferredSensorNames)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], preferred, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }
        return names.Count > 0 ? 0 : -1;
    }
}
