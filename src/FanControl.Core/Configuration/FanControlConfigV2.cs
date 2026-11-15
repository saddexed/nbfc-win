namespace FanControl.Core.Configuration;

// XML-compatible with NBFC's FanControlConfigV2 (StagWare.FanControl.Configurations).
// Property names, element names and defaults match the original so existing
// NBFC config files load unchanged.

public class FanControlConfigV2
{
    public string? NotebookModel { get; set; }
    public string? Author { get; set; }
    public int EcPollInterval { get; set; } = 3000;
    public bool ReadWriteWords { get; set; }
    public int CriticalTemperature { get; set; } = 75;
    public List<FanConfiguration> FanConfigurations { get; set; } = [];
    public List<RegisterWriteConfiguration> RegisterWriteConfigurations { get; set; } = [];
}

public class FanConfiguration
{
    /// <summary>Used when a fan has no thresholds configured (same values as NBFC).</summary>
    public static IReadOnlyList<TemperatureThreshold> DefaultTemperatureThresholds { get; } =
    [
        new(0, 0, 0),
        new(60, 48, 10),
        new(63, 55, 20),
        new(66, 59, 50),
        new(68, 63, 70),
        new(71, 67, 100),
    ];

    public int ReadRegister { get; set; }
    public int WriteRegister { get; set; }
    public int MinSpeedValue { get; set; }
    public int MaxSpeedValue { get; set; }
    public bool IndependentReadMinMaxValues { get; set; }
    public int MinSpeedValueRead { get; set; }
    public int MaxSpeedValueRead { get; set; }
    public bool ResetRequired { get; set; }
    public int FanSpeedResetValue { get; set; }
    public string? FanDisplayName { get; set; }
    public List<TemperatureThreshold> TemperatureThresholds { get; set; } = [];
    public List<FanSpeedPercentageOverride> FanSpeedPercentageOverrides { get; set; } = [];
}

public class TemperatureThreshold
{
    private float _fanSpeed;

    public TemperatureThreshold() { }

    public TemperatureThreshold(int upThreshold, int downThreshold, float fanSpeed)
    {
        UpThreshold = upThreshold;
        DownThreshold = downThreshold;
        FanSpeed = fanSpeed;
    }

    public int UpThreshold { get; set; }
    public int DownThreshold { get; set; }

    /// <summary>Fan speed in percent, clamped to 0-100 like NBFC.</summary>
    public float FanSpeed
    {
        get => _fanSpeed;
        set => _fanSpeed = Math.Clamp(value, 0f, 100f);
    }
}

[Flags]
public enum OverrideTargetOperation
{
    Read = 1,
    Write = 2,
    ReadWrite = Read | Write,
}

public class FanSpeedPercentageOverride
{
    public float FanSpeedPercentage { get; set; }
    public int FanSpeedValue { get; set; }
    public OverrideTargetOperation TargetOperation { get; set; } = OverrideTargetOperation.ReadWrite;
}

public enum RegisterWriteMode
{
    Set,
    And,
    Or,
}

public enum RegisterWriteOccasion
{
    OnWriteFanSpeed,
    OnInitialization,
}

public class RegisterWriteConfiguration
{
    public RegisterWriteMode WriteMode { get; set; }
    public RegisterWriteOccasion WriteOccasion { get; set; }
    public int Register { get; set; }
    public int Value { get; set; }
    public bool ResetRequired { get; set; }
    public int ResetValue { get; set; }
    public RegisterWriteMode ResetWriteMode { get; set; }
    public string? Description { get; set; }
}
