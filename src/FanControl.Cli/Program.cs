using System.Globalization;
using FanControl.Ipc;

// fanctl - command-line client for the nbfc-win service (replaces nbfc.exe).

var client = new FanControlClient();

try
{
    return args switch
    {
        [] or ["status"] => await PrintStatusAsync(),
        ["set", var fan, var speed] => await SetSpeedAsync(fan, speed),
        ["readonly", var onOff] => await RunAsync(new IpcRequest(Commands.SetReadOnly, Value: ParseOnOff(onOff))),
        ["config", "list"] => await ListConfigsAsync(),
        ["config", "set", .. var name] when name.Length > 0 => await RunAsync(new IpcRequest(Commands.SetConfig, ConfigId: string.Join(' ', name))),
        ["start"] => await RunAsync(new IpcRequest(Commands.Start)),
        ["stop"] => await RunAsync(new IpcRequest(Commands.Stop)),
        ["-h" or "--help" or "help"] => Usage(0),
        _ => Usage(2),
    };
}
catch (Exception ex) when (ex is ServiceUnavailableException or FormatException or TimeoutException or OperationCanceledException or IOException)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    return 1;
}

async Task<int> PrintStatusAsync()
{
    var response = await client.GetStatusAsync();
    if (response.Status is { } status)
        PrintStatus(status);
    return Report(response, printStatus: false);
}

async Task<int> SetSpeedAsync(string fanArg, string speedArg)
{
    float speed = speedArg.Equals("auto", StringComparison.OrdinalIgnoreCase)
        ? Protocol.AutoSpeed
        : float.Parse(speedArg.TrimEnd('%'), CultureInfo.InvariantCulture);

    int? fan = null;
    if (!fanArg.Equals("all", StringComparison.OrdinalIgnoreCase))
    {
        if (int.TryParse(fanArg, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
        {
            fan = index;
        }
        else
        {
            // Accept a fan display name such as "CPU".
            var status = (await client.GetStatusAsync()).Status;
            int found = Array.FindIndex(status?.Fans ?? [], f => f.Name.Equals(fanArg, StringComparison.OrdinalIgnoreCase));
            if (found < 0)
                throw new FormatException($"No fan named '{fanArg}'. Use an index (0, 1, ...), a fan name, or 'all'.");
            fan = found;
        }
    }

    return await RunAsync(new IpcRequest(Commands.SetSpeed, Fan: fan, Speed: speed));
}

async Task<int> ListConfigsAsync()
{
    var response = await client.SendAsync(new IpcRequest(Commands.ListConfigs));
    foreach (var name in response.Configs ?? [])
        Console.WriteLine(name);
    return Report(response, printStatus: false);
}

async Task<int> RunAsync(IpcRequest request) => Report(await client.SendAsync(request), printStatus: true);

static int Report(IpcResponse response, bool printStatus)
{
    if (!response.Ok)
    {
        Console.Error.WriteLine($"error: {response.Error}");
        return 1;
    }
    if (printStatus && response.Status is { } status)
        PrintStatus(status);
    return 0;
}

static void PrintStatus(ServiceStatus s)
{
    string state = s.Suspended ? "suspended" : s.Enabled ? (s.ReadOnly ? "running (read-only)" : "running") : "stopped";
    Console.WriteLine($"Service:      {state}{(s.FailSafe ? "  ** FAIL-SAFE: fans handed to BIOS **" : "")}");
    Console.WriteLine($"Config:       {s.ConfigId ?? "(none)"}");
    if (s.Temperature is { } t)
        Console.WriteLine($"Temperature:  {t:F1} °C  ({s.TemperatureSource})");
    if (s.LastError is { } err)
        Console.WriteLine($"Last error:   {err}");

    for (int i = 0; i < s.Fans.Length; i++)
    {
        var f = s.Fans[i];
        string mode = f.CriticalMode ? "CRITICAL" : f.AutoControl ? "auto" : $"fixed {f.RequestedSpeed:F0}%";
        Console.WriteLine($"Fan {i} {f.Name,-8} current {f.CurrentSpeed,5:F1}%   target {f.TargetSpeed,5:F1}%   [{mode}]");
    }
}

static bool ParseOnOff(string value) => value.ToLowerInvariant() switch
{
    "on" or "true" or "1" => true,
    "off" or "false" or "0" => false,
    _ => throw new FormatException($"Expected on/off, got '{value}'."),
};

static int Usage(int exitCode)
{
    Console.WriteLine("""
        fanctl - control the nbfc-win service

          fanctl [status]                 Show temperature and fan speeds
          fanctl set <fan|all> <0-100|auto>
                                          Set a fan (index like 0, or name like CPU) to a fixed speed or auto
          fanctl readonly <on|off>        Monitor only / allow writing to the EC
          fanctl config list              List available NBFC configs
          fanctl config set <name>        Select a config (e.g. "HP Pavilion Gaming 15-ec2xxx")
          fanctl start | stop             Enable / disable fan control (stop hands fans back to the BIOS)
        """);
    return exitCode;
}
