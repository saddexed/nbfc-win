using FanControl.Ipc;

namespace FanControl.Presentation.Tests;

public class CurveEditorModelTests
{
    private static ConfigCurves Sample(string mode = CurveModes.Linear, int critical = 85, bool customized = false) => new(
        "HP", critical,
        [
            new("CPU", [new(45, 0), new(55, 20), new(65, 40)]),
            new("GPU", [new(50, 10), new(70, 80)]),
        ],
        mode, Hysteresis: 5, UpdatePeriodMs: 5000, Customized: customized);

    [Fact]
    public void Load_SortsDeduplicatesAndClamps()
    {
        var curves = Sample() with
        {
            Fans = [new("CPU", [new(70, 50), new(40, 120), new(70, 60), new(200, -5)])],
            Hysteresis = 99,
            UpdatePeriodMs = 10,
            CriticalTemperature = 10,
        };
        var model = new CurveEditorModel(curves);

        Assert.Equal([40, 70, 120], model.Points.Select(p => p.Temperature));
        Assert.Equal([100f, 60f, 0f], model.Points.Select(p => p.Speed)); // last duplicate wins
        Assert.Equal(CurveEditorModel.MaxHysteresis, model.Hysteresis);
        Assert.Equal(CurveEditorModel.MinUpdatePeriodMs, model.UpdatePeriodMs);
        Assert.Equal(CurveEditorModel.MinCriticalTemperature, model.CriticalTemperature);
        Assert.False(model.IsDirty);
        Assert.Equal(0, model.SelectedIndex);
    }

    [Fact]
    public void AddPoint_InsertsSortedSelectsAndRejectsDuplicates()
    {
        var model = new CurveEditorModel(Sample());

        int index = model.AddPoint(60, 33.4f);

        Assert.Equal(2, index);
        Assert.Equal([45, 55, 60, 65], model.Points.Select(p => p.Temperature));
        Assert.Equal(33f, model.Points[2].Speed); // whole percent
        Assert.Equal(2, model.SelectedIndex);
        Assert.True(model.IsDirty);
        Assert.Equal(-1, model.AddPoint(60, 50));
    }

    [Fact]
    public void RemovePoint_KeepsAtLeastOnePoint()
    {
        var model = new CurveEditorModel(Sample());
        model.FanIndex = 1;

        Assert.True(model.RemovePoint(1));
        Assert.Equal(0, model.SelectedIndex);
        Assert.False(model.RemovePoint(0));
        Assert.Single(model.Points);
    }

    [Fact]
    public void MovePoint_IsClampedBetweenNeighbours()
    {
        var model = new CurveEditorModel(Sample());

        model.MovePoint(1, temperature: 90, speed: 150);
        Assert.Equal(64, model.Points[1].Temperature); // next point is at 65
        Assert.Equal(100f, model.Points[1].Speed);

        model.MovePoint(1, temperature: 10, speed: -3);
        Assert.Equal(46, model.Points[1].Temperature); // previous point is at 45
        Assert.Equal(0f, model.Points[1].Speed);

        model.MovePoint(0, temperature: -20, speed: 0);
        Assert.Equal(0, model.Points[0].Temperature);
        model.MovePoint(2, temperature: 500, speed: 0);
        Assert.Equal(CurveEditorModel.MaxTemperature, model.Points[2].Temperature);
    }

    [Fact]
    public void Nudge_MovesSelectedPoint()
    {
        var model = new CurveEditorModel(Sample());
        model.SelectedIndex = 1;

        model.Nudge(5, 0);
        model.Nudge(0, -5);

        Assert.Equal(60, model.Points[1].Temperature);
        Assert.Equal(15f, model.Points[1].Speed);
    }

    [Fact]
    public void SelectingFanOrPoint_DoesNotMarkDirty()
    {
        var model = new CurveEditorModel(Sample());
        int changes = 0;
        model.Changed += (_, _) => changes++;

        model.FanIndex = 1;
        model.SelectedIndex = 1;

        Assert.False(model.IsDirty);
        Assert.Equal(2, changes);
        Assert.Equal([50, 70], model.Points.Select(p => p.Temperature));
    }

    [Fact]
    public void SettingSameValue_IsNotAChange()
    {
        var model = new CurveEditorModel(Sample());
        model.Hysteresis = 5;
        model.StepMode = false;
        Assert.False(model.IsDirty);
        model.StepMode = true;
        Assert.True(model.IsDirty);
    }

    [Fact]
    public void CurvePath_Linear_FlatEndsAndCriticalJump()
    {
        var model = new CurveEditorModel(Sample(critical: 85));

        Assert.Equal(
            [(0f, 0f), (45f, 0f), (55f, 20f), (65f, 40f), (85f, 40f), (85f, 100f), (100f, 100f)],
            model.CurvePath());
    }

    [Fact]
    public void CurvePath_Step_HoldsPreviousSpeedUntilEachPoint()
    {
        var model = new CurveEditorModel(Sample(CurveModes.Step, critical: 85));
        model.FanIndex = 1;

        Assert.Equal(
            [(0f, 10f), (50f, 10f), (70f, 10f), (70f, 80f), (85f, 80f), (85f, 100f), (100f, 100f)],
            model.CurvePath());
    }

    [Fact]
    public void CurvePath_LastPointPastCritical_StaysFlat()
    {
        var model = new CurveEditorModel(Sample(critical: 60));
        model.FanIndex = 1; // last point at 70 > critical 60

        Assert.Equal((100f, 80f), model.CurvePath()[^1]);
    }

    [Theory]
    [InlineData(85, 100)]   // 95 rounds up to 100, the minimum
    [InlineData(95, 110)]   // room for the critical zone
    [InlineData(115, 120)]  // never past 120
    public void AxisMaxTemperature(int critical, int expected)
    {
        Assert.Equal(expected, new CurveEditorModel(Sample(critical: critical)).AxisMaxTemperature);
    }

    [Fact]
    public void CopyToOtherFans_CopiesIndependentPoints()
    {
        var model = new CurveEditorModel(Sample());

        model.CopyToOtherFans();
        model.FanIndex = 1;
        model.MovePoint(0, 46, 5);
        model.FanIndex = 0;

        Assert.Equal(45, model.Points[0].Temperature); // GPU edit didn't touch CPU
        model.FanIndex = 1;
        Assert.Equal([46, 55, 65], model.Points.Select(p => p.Temperature));
        Assert.True(model.IsDirty);
    }

    [Fact]
    public void ToConfigCurves_CarriesEdits()
    {
        var model = new CurveEditorModel(Sample());
        model.StepMode = true;
        model.Hysteresis = 3;
        model.UpdatePeriodMs = 2500;
        model.CriticalTemperature = 90;
        model.AddPoint(75, 70);

        var curves = model.ToConfigCurves();

        Assert.Equal(CurveModes.Step, curves.Mode);
        Assert.Equal(3, curves.Hysteresis);
        Assert.Equal(2500, curves.UpdatePeriodMs);
        Assert.Equal(90, curves.CriticalTemperature);
        Assert.Equal("HP", curves.ConfigId);
        Assert.Equal([new CurvePoint(45, 0), new(55, 20), new(65, 40), new(75, 70)], curves.Fans[0].Points);
        Assert.Equal(["CPU", "GPU"], curves.Fans.Select(f => f.Name));
    }

    [Fact]
    public void MarkSaved_ClearsDirtyAndEnablesReset()
    {
        var model = new CurveEditorModel(Sample(customized: false));
        Assert.False(model.CanReset);
        model.AddPoint(75, 70);

        model.MarkSaved();

        Assert.False(model.IsDirty);
        Assert.True(model.CanReset);
        Assert.Equal(4, model.Points.Count);
    }

    [Fact]
    public void Load_ResetsDirty()
    {
        var model = new CurveEditorModel(Sample());
        model.AddPoint(75, 70);

        model.Load(Sample());

        Assert.False(model.IsDirty);
        Assert.Equal(3, model.Points.Count);
    }

    [Fact]
    public void CriticalTemperature_IsPerFan()
    {
        var model = new CurveEditorModel(Sample(critical: 85) with
        {
            Fans = [new("CPU", [new(45, 0)], 80), new("GPU", [new(50, 10)])], // GPU: none of its own -> the default 85
        });
        Assert.Equal(80, model.CriticalTemperature);
        model.FanIndex = 1;
        Assert.Equal(85, model.CriticalTemperature);

        model.CriticalTemperature = 90; // GPU only
        model.FanIndex = 0;
        Assert.Equal(80, model.CriticalTemperature);
        Assert.True(model.IsDirty);

        var curves = model.ToConfigCurves();
        Assert.Equal(80, curves.Fans[0].CriticalTemperature);
        Assert.Equal(90, curves.Fans[1].CriticalTemperature);
    }

    [Fact]
    public void StepMode_IsPerFan()
    {
        var model = new CurveEditorModel(Sample(CurveModes.Linear) with
        {
            Fans = [new("CPU", [new(45, 0)]), new("GPU", [new(50, 10)], Mode: CurveModes.Step)], // CPU: the profile's
        });
        Assert.False(model.StepMode);
        model.FanIndex = 1;
        Assert.True(model.StepMode);

        model.StepMode = false; // GPU only
        model.FanIndex = 0;
        model.StepMode = true;
        Assert.True(model.IsDirty);

        var curves = model.ToConfigCurves();
        Assert.Equal(CurveModes.Step, curves.Fans[0].Mode);
        Assert.Equal(CurveModes.Linear, curves.Fans[1].Mode);
    }

    [Fact]
    public void CopyToOtherFans_CopiesPointsAndMode_NotTheCriticalTemperature()
    {
        var model = new CurveEditorModel(Sample(CurveModes.Linear) with
        {
            Fans = [new("CPU", [new(45, 0), new(60, 50)], 80), new("GPU", [new(50, 10)], 88)],
        });
        model.StepMode = true;
        model.CopyToOtherFans();

        model.FanIndex = 1;
        Assert.True(model.StepMode);
        Assert.Equal([45, 60], model.Points.Select(p => p.Temperature));
        Assert.Equal(88, model.CriticalTemperature);
    }
}
