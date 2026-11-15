using System.Globalization;
using FanControl.Hardware;

// Read-only EC probe built on PawnIO. Intentionally has no write command.

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    PrintUsage();
    return 0;
}

try
{
    switch (args[0].ToLowerInvariant())
    {
        case "info":
        {
            Console.WriteLine($"PawnIOLib version: {PawnIoEcPorts.GetLibraryVersion()}");
            using var s = EcSession.Open();
            Console.WriteLine($"LpcACPIEC module loaded. EC status register: 0x{s.Ports.ReadPort(EmbeddedController.CommandPort):X2}");
            Console.WriteLine($"Test read of register 0x00: 0x{s.Ec.ReadByte(0):X2}");
            return 0;
        }

        case "read":
        {
            if (args.Length < 2)
                return Fail("read needs at least one register.");
            var registers = args.Skip(1).Select(ParseRegister).ToArray();
            using var s = EcSession.Open();
            foreach (byte reg in registers)
            {
                byte v = s.Ec.ReadByte(reg);
                Console.WriteLine($"reg {reg,3} (0x{reg:X2}) = {v,3} (0x{v:X2})");
            }
            return 0;
        }

        case "dump":
        {
            using var s = EcSession.Open();
            PrintTable(ReadAll(s.Ec));
            return 0;
        }

        case "monitor":
            return Monitor(args.Skip(1).ToArray());

        case "temp":
        {
            using var source = new LhmCpuTemperatureSource();
            Console.WriteLine($"Sensor: {source.DisplayName}");
            for (int i = 0; i < 5; i++)
            {
                Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {source.GetTemperature():F1} °C");
                Thread.Sleep(1000);
            }
            return 0;
        }

        default:
            return Fail($"Unknown command '{args[0]}'.");
    }
}
catch (Exception ex) when (ex is PawnIoException or TimeoutException or FormatException or UnauthorizedAccessException or InvalidOperationException)
{
    return Fail(ex.Message);
}

static int Monitor(string[] args)
{
    int intervalMs = 1000;
    int? count = null;
    var registers = new List<byte>();
    for (int i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "-i" or "--interval": intervalMs = ParseOption(args, ref i, min: 1); break;
            case "-n" or "--count": count = ParseOption(args, ref i, min: 0); break;
            default: registers.Add(ParseRegister(args[i])); break;
        }
    }

    using var s = EcSession.Open();
    bool stop = false;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop = true; };

    if (registers.Count > 0)
    {
        Console.WriteLine("time      " + string.Join(" ", registers.Select(r => $"{"r" + r,5}")));
        for (int n = 0; !stop && (count is null || n < count); n++)
        {
            var values = registers.Select(r => s.Ec.ReadByte(r)).ToArray();
            Console.WriteLine($"{DateTime.Now:HH:mm:ss}  " + string.Join(" ", values.Select(v => $"{v,5}")));
            Thread.Sleep(intervalMs);
        }
    }
    else
    {
        Console.WriteLine("Watching all registers; printing only changes. Ctrl+C to stop.");
        byte[] previous = ReadAll(s.Ec);
        for (int n = 0; !stop && (count is null || n < count); n++)
        {
            Thread.Sleep(intervalMs);
            byte[] current = ReadAll(s.Ec);
            for (int r = 0; r < 256; r++)
                if (current[r] != previous[r])
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss}  reg {r,3} (0x{r:X2}): {previous[r],3} -> {current[r],3}");
            previous = current;
        }
    }
    return 0;
}

static int ParseOption(string[] args, ref int i, int min)
{
    string name = args[i];
    if (++i >= args.Length)
        throw new FormatException($"{name} needs a value.");
    if (!int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < min)
        throw new FormatException($"{name} must be an integer >= {min}.");
    return value;
}

static byte[] ReadAll(EmbeddedController ec)
{
    var values = new byte[256];
    for (int r = 0; r < 256; r++)
        values[r] = ec.ReadByte((byte)r);
    return values;
}

static void PrintTable(byte[] values)
{
    Console.WriteLine("      " + string.Join(" ", Enumerable.Range(0, 16).Select(c => $"_{c:X}")));
    for (int row = 0; row < 16; row++)
        Console.WriteLine($"{row:X}_ |  " + string.Join(" ", values.Skip(row * 16).Take(16).Select(v => v.ToString("X2"))));
}

static byte ParseRegister(string text)
{
    // NBFC configs use decimal register numbers; accept 0x-prefixed hex too.
    int value = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? int.Parse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : int.Parse(text, CultureInfo.InvariantCulture);
    if (value is < 0 or > 255)
        throw new FormatException($"Register {text} is out of range (0-255).");
    return (byte)value;
}

static int Fail(string message)
{
    Console.Error.WriteLine($"error: {message}");
    return 1;
}

static void PrintUsage() => Console.WriteLine("""
    ec-probe2 - read-only embedded controller probe (PawnIO). Must run as administrator.

    Usage:
      ec-probe2 info                         Check PawnIO + EC access
      ec-probe2 read <reg> [<reg>...]        Read registers (decimal like NBFC configs, or 0x2E)
      ec-probe2 dump                         Print all 256 registers as a hex table
      ec-probe2 temp                         Read the CPU temperature (LibreHardwareMonitor) 5 times
      ec-probe2 monitor [regs...] [-i ms] [-n count]
                                             Poll given registers, or print changes across all registers

    Example (HP Pavilion Gaming 15-ec2xxx fan registers):
      ec-probe2 monitor 46 47 44 45
    """);

sealed class EcSession : IDisposable
{
    public PawnIoEcPorts Ports { get; }
    public EcMutexLock Lock { get; }
    public EmbeddedController Ec { get; }

    private EcSession(PawnIoEcPorts ports, EcMutexLock ecLock)
    {
        Ports = ports;
        Lock = ecLock;
        Ec = new EmbeddedController(ports, ecLock);
    }

    public static EcSession Open()
    {
        if (System.Diagnostics.Process.GetProcessesByName("NbfcService").Length > 0)
            Console.Error.WriteLine("Note: NbfcService is running. Access is serialized with it via the shared ISA bus mutex, but values may change as NBFC writes.");

        var ports = PawnIoEcPorts.Open();
        try
        {
            return new EcSession(ports, new EcMutexLock());
        }
        catch
        {
            ports.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Lock.Dispose();
        Ports.Dispose();
    }
}
