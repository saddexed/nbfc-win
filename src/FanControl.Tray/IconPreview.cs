using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FanControl.Tray;

/// <summary>Renders a contact sheet of tray icons on dark and light taskbar colours (dev aid).</summary>
internal static class IconPreview
{
    public static void Write(string directory)
    {
        Directory.CreateDirectory(directory);
        (string Text, IconTone Tone)[] samples =
        [
            ("45", IconTone.Normal), ("59", IconTone.Normal), ("68", IconTone.Warm),
            ("82", IconTone.Hot), ("100", IconTone.Hot), ("-", IconTone.Inactive), ("!", IconTone.Inactive),
        ];
        int[] sizes = [16, 24, 32];
        const int zoom = 4, pad = 8;

        foreach (bool light in new[] { false, true })
        {
            int cell = 32 * zoom + pad;
            using var sheet = new Bitmap(samples.Length * cell + pad, sizes.Length * cell + pad);
            using var g = Graphics.FromImage(sheet);
            g.Clear(light ? Color.FromArgb(243, 243, 243) : Color.FromArgb(32, 32, 32));
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            for (int row = 0; row < sizes.Length; row++)
            for (int col = 0; col < samples.Length; col++)
            {
                using var icon = TrayIconRenderer.RenderBitmap(samples[col].Text, samples[col].Tone, sizes[row], light);
                int s = sizes[row] * zoom;
                g.DrawImage(icon, new Rectangle(pad + col * cell, pad + row * cell, s, s));
            }

            sheet.Save(Path.Combine(directory, light ? "icons-light.png" : "icons-dark.png"), ImageFormat.Png);
        }

        WriteWindow(directory, Presentation.AppTheme.Light, "light");
        WriteWindow(directory, Presentation.AppTheme.Dark, "dark");
    }

    /// <summary>
    /// Renders each window with sample data: <c>window-&lt;dashboard|dashboard-critical|dashboard-offline|curves|settings&gt;-&lt;theme&gt;.png</c>, and the open
    /// config list (<c>dropdown-&lt;theme&gt;.png</c>).
    /// </summary>
    private static void WriteWindow(string directory, Presentation.AppTheme theme, string name)
    {
#pragma warning disable WFO5001 // standard controls (combo box) follow the colour mode
        Application.SetColorMode(theme == Presentation.AppTheme.Dark ? SystemColorMode.Dark : SystemColorMode.Classic);
#pragma warning restore WFO5001
        var fluent = Ui.MainForm.ThemeFor(theme);
        var status = new Ipc.ServiceStatus(
            Enabled: true, ReadOnly: false, Suspended: false, FailSafe: false,
            ConfigId: "HP Pavilion Gaming 15-ec2xxx", NotebookModel: "HP Pavilion Gaming 15 - ec2xxx",
            Temperature: 64.4f, TemperatureSource: "AMD Ryzen 7 5800H with Radeon Graphics - Core (Tctl/Tdie)",
            Fans:
            [
                new("CPU", TargetSpeed: 20, CurrentSpeed: 19, RequestedSpeed: 101, AutoControl: true, CriticalMode: false, 64.4f, "CPU"),
                new("GPU", TargetSpeed: 80, CurrentSpeed: 62, RequestedSpeed: 80, AutoControl: false, CriticalMode: false, 64.4f, "CPU"),
            ],
            LastError: null,
            Gpu: new Ipc.GpuInfo("NVIDIA GeForce RTX 3050 Laptop GPU", Active: false, Temperature: null));

        var curves = new Ipc.ConfigCurves("HP Pavilion Gaming 15-ec2xxx", 85,
        [
            new("CPU", [new(45, 0), new(55, 20), new(65, 40), new(72, 65), new(78, 100)], 85, Ipc.CurveModes.Linear),
            new("GPU", [new(50, 0), new(60, 30), new(75, 80)], 87, Ipc.CurveModes.Step),
        ], Ipc.CurveModes.Linear, Hysteresis: 5, UpdatePeriodMs: 5000, Customized: true);

        // Requests succeed and change nothing; get-curves returns the sample curves.
        Task<Ipc.IpcResponse?> Send(Ipc.IpcRequest request) => Task.FromResult<Ipc.IpcResponse?>(request.Command == Ipc.Commands.GetCurves
            ? new Ipc.IpcResponse(true, Status: status, Curves: curves)
            : Ipc.IpcResponse.Success(status));

        var uiSettings = new Presentation.UiSettings { Theme = theme };
        Ui.MainForm Window() => Offscreen(new Ui.MainForm(fluent, Send, () => Task.FromResult(new[] { "HP Pavilion Gaming Laptop 15-ec2xxx" }), uiSettings, _ => { }));

        using (var main = Window())
        {
            main.UpdateStatus(status, null);
            Snap(main, directory, "dashboard", name);
            main.ShowTabAsync(Ui.MainTab.Curves).GetAwaiter().GetResult();
            main.UpdateStatus(status, null);
            Pump();
            if (main.Curves?.Model is { } model)
                model.SelectedIndex = 2;
            Snap(main, directory, "curves", name);
            main.ShowTabAsync(Ui.MainTab.Settings).GetAwaiter().GetResult();
            Snap(main, directory, "settings", name);
            main.ShowSetup();
            Snap(main, directory, "setup", name);
        }
        // Critical: the GPU above its limit, both fans at 100%.
        var critical = status with
        {
            Gpu = status.Gpu! with { Active = true, Temperature = 88f },
            Fans = [.. status.Fans.Select(f => f with { CriticalMode = true, CurrentSpeed = 100, TargetSpeed = 100 })],
        };
        critical.Fans[1] = critical.Fans[1] with { Temperature = 88f, Sensor = "GPU" };
        using (var main = Window())
        {
            main.UpdateStatus(critical, null);
            Snap(main, directory, "dashboard-critical", name);
        }
        using (var main = Window())
        {
            main.UpdateStatus(null, "The nbfc-win service is not running.");
            Snap(main, directory, "dashboard-offline", name);
        }

        var bundle = new Core.Configuration.ConfigBundle
        {
            Id = "HP Pavilion Gaming Laptop 15-ec2xxx",
            Config = new Core.Configuration.FanControlConfigV2
            {
                NotebookModel = "HP Pavilion Gaming Laptop 15-ec2xxx", Author = "nbfc-win", EcPollInterval = 1000, CriticalTemperature = 80,
                FanConfigurations =
                [
                    new() { FanDisplayName = "CPU", ReadRegister = 47, WriteRegister = 45, MaxSpeedValue = 100, ResetRequired = true, FanSpeedResetValue = 255,
                        TemperatureThresholds = [new(0, 0, 0), new(60, 48, 10), new(64, 55, 20), new(68, 59, 50)] },
                    new() { FanDisplayName = "GPU", ReadRegister = 46, WriteRegister = 44, MaxSpeedValue = 100, ResetRequired = true, FanSpeedResetValue = 255 },
                ],
                RegisterWriteConfigurations = [new() { Register = 98, Value = 0, WriteOccasion = Core.Configuration.RegisterWriteOccasion.OnInitialization, Description = "Manual fan mode" }],
            },
            Sensors = new Core.SensorRegisters(87, 183),
        };
        using (var main = Window())
        {
            main.ShowEditor(new Presentation.ConfigEditorModel(bundle, isNew: false));
            Snap(main, directory, "editor", name);
        }

        // The open config list, as the popup shows it (long list: filter box and scrollbar).
        using var list = new Ui.DropDownList { Font = Ui.FluentTheme.Body, Theme = fluent };
        var configs = Enumerable.Range(0, 40).Select(i => i == 7 ? "HP Pavilion Gaming 15-ec2xxx" : $"Sample Laptop {i:00}").ToArray();
        list.Show(configs, "HP Pavilion Gaming 15-ec2xxx", filterable: true, minWidth: 300, maxHeight: 2000);
        using var bitmap = new Bitmap(list.Width, list.Height);
        list.CreateControl();
        list.DrawToBitmap(bitmap, new Rectangle(Point.Empty, list.Size));
        bitmap.Save(Path.Combine(directory, $"dropdown-{name}.png"), ImageFormat.Png);
    }

    private static T Offscreen<T>(T form) where T : Form
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-5000, -5000);
        form.ShowInTaskbar = false;
        form.Show();
        Pump();
        return form;
    }

    private static void Pump()
    {
        for (int i = 0; i < 20; i++)
            Application.DoEvents();
    }

    private static void Snap(Form form, string directory, string page, string theme)
    {
        Pump();
        Capture(form, Path.Combine(directory, $"window-{page}-{theme}.png"));
    }

    /// <summary>Client area only (the title bar is drawn by Windows and DrawToBitmap doesn't capture it correctly).</summary>
    private static void Capture(Form form, string path)
    {
        using var bitmap = new Bitmap(form.ClientSize.Width, form.ClientSize.Height);
        using (var full = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(full, new Rectangle(Point.Empty, form.Size));
            var origin = form.PointToScreen(Point.Empty);
            using var g = Graphics.FromImage(bitmap);
            g.DrawImage(full, new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                new Rectangle(origin.X - form.Left, origin.Y - form.Top, bitmap.Width, bitmap.Height), GraphicsUnit.Pixel);
        }
        bitmap.Save(path, ImageFormat.Png);
    }
}
