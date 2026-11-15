using FanControl.Ipc;

namespace FanControl.Presentation.Tests;

public class StatusTextTests
{
    private static readonly FanInfo Auto = new("CPU", TargetSpeed: 20.4f, CurrentSpeed: 19, RequestedSpeed: 101, AutoControl: true, CriticalMode: false);
    private static readonly FanInfo Fixed = new("GPU", TargetSpeed: 80, CurrentSpeed: 62, RequestedSpeed: 80, AutoControl: false, CriticalMode: false);

    private static ServiceStatus Status(bool enabled = true, bool readOnly = false, bool suspended = false, bool failSafe = false,
        float? temperature = 64.4f, string? error = null, params FanInfo[] fans) =>
        new(enabled, readOnly, suspended, failSafe, "HP", "HP Pavilion", temperature, "Tctl", fans.Length == 0 ? [Auto, Fixed] : fans, error);

    [Fact]
    public void State_ReflectsMode()
    {
        Assert.Equal("Disconnected", StatusText.State(null));
        Assert.Equal("Suspended", StatusText.State(Status(suspended: true)));
        Assert.Equal("Stopped", StatusText.State(Status(enabled: false)));
        Assert.Equal("Monitoring (read-only)", StatusText.State(Status(readOnly: true)));
        Assert.Equal("Controlling fans", StatusText.State(Status()));
    }

    [Fact]
    public void Temperature_WheneverReported()
    {
        Assert.Equal("64 °C", StatusText.Temperature(Status()));
        Assert.Equal("64 °C", StatusText.Temperature(Status(enabled: false))); // control off: still monitored
        Assert.Equal("--", StatusText.Temperature(Status(temperature: null)));
        Assert.Equal("--", StatusText.Temperature(null));
    }

    [Theory]
    [InlineData(59.9f, TemperatureTone.Normal)]
    [InlineData(60f, TemperatureTone.Warm)]
    [InlineData(75f, TemperatureTone.Hot)]
    public void Tone_Thresholds(float t, TemperatureTone expected) => Assert.Equal(expected, StatusText.Tone(t));

    [Fact]
    public void Tone_UnknownWithoutTemperature() => Assert.Equal(TemperatureTone.Unknown, StatusText.Tone(Status(enabled: false, temperature: null)));

    [Fact]
    public void Message_PrioritisesFailSafeThenCriticalThenError()
    {
        var critical = Auto with { CriticalMode = true };
        Assert.Equal(MessageSeverity.Error, StatusText.Message(Status(failSafe: true, fans: critical))!.Severity);
        Assert.Equal("Critical temperature", StatusText.Message(Status(error: "x", fans: critical))!.Title);
        Assert.Equal("boom", StatusText.Message(Status(error: "boom"))!.Text);
        Assert.Null(StatusText.Message(Status()));
        Assert.Equal("pipe gone", StatusText.Message(null, "pipe gone")!.Text);
    }

    [Fact]
    public void FanTexts()
    {
        Assert.Equal("auto", StatusText.FanMode(Auto));
        Assert.Equal("critical", StatusText.FanMode(Fixed with { CriticalMode = true }));
        Assert.Equal(20, StatusText.SliderValue(Auto));  // auto: shows the curve's target
        Assert.Equal(80, StatusText.SliderValue(Fixed)); // fixed: the requested speed
    }

    [Fact]
    public void SliderValue_InAuto_KeepsTheSpeedForLater()
    {
        Assert.Equal(55, StatusText.SliderValue(Auto, shown: 55)); // moved while in auto: not overwritten
        Assert.Equal(80, StatusText.SliderValue(Fixed, shown: 55)); // fixed: follows the service
    }

    [Fact]
    public void GpuTexts()
    {
        var active = new GpuInfo("RTX 3050", Active: true, Temperature: 52.4f);
        var asleep = new GpuInfo("RTX 3050", Active: false, Temperature: null);
        Assert.Equal("52 °C", StatusText.GpuTemperature(active));
        Assert.Equal("GPU", StatusText.GpuLabel(active));
        Assert.Equal("--", StatusText.GpuTemperature(asleep));
        Assert.Equal("GPU · Inactive", StatusText.GpuLabel(asleep));
        Assert.Equal("--", StatusText.GpuTemperature(active with { Temperature = null }));
        Assert.Equal(TemperatureTone.Unknown, StatusText.GpuTone(asleep));
        Assert.Equal(TemperatureTone.Normal, StatusText.GpuTone(active));
    }

    [Fact]
    public void CanWrite_OnlyWhenControlling()
    {
        Assert.True(StatusText.CanWrite(Status()));
        Assert.False(StatusText.CanWrite(Status(readOnly: true)));
        Assert.False(StatusText.CanWrite(Status(enabled: false)));
        Assert.False(StatusText.CanWrite(Status(suspended: true)));
        Assert.False(StatusText.CanWrite(null));
    }

    [Fact]
    public void FanTemperature_NamesTheSensorOnlyWhenItIsNotTheFans()
    {
        Assert.Equal("46 °C", StatusText.FanTemperature(Fixed with { Temperature = 46.4f, Sensor = "GPU" }));
        Assert.Equal("64 °C (CPU)", StatusText.FanTemperature(Fixed with { Temperature = 64f, Sensor = "CPU" })); // GPU asleep
        Assert.Equal("64 °C (CPU)", StatusText.FanTemperature(Fixed with { Name = "Fan #1", Temperature = 64f, Sensor = "CPU" }));
        Assert.Equal("", StatusText.FanTemperature(Fixed)); // older service: not reported
    }
}
