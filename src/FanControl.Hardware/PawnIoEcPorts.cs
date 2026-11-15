using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace FanControl.Hardware;

/// <summary>EC port I/O through the signed PawnIO driver and its LpcACPIEC module.</summary>
public sealed class PawnIoEcPorts : IEcPortIo, IDisposable
{
    private const string ModuleResource = "PawnIO.LpcACPIEC.bin";

    private readonly PawnIoHandle _handle;
    private readonly ulong[] _in2 = new ulong[2];
    private readonly ulong[] _in1 = new ulong[1];
    private readonly ulong[] _out1 = new ulong[1];

    private PawnIoEcPorts(PawnIoHandle handle) => _handle = handle;

    /// <summary>Opens the PawnIO driver and loads the EC module. Requires elevation.</summary>
    public static PawnIoEcPorts Open()
    {
        PawnIoNative.EnsureResolver();

        byte[] blob = LoadModuleBlob();
        ThrowIfFailed(PawnIoNative.pawnio_open(out var handle), "open the PawnIO driver (is it installed, and are you running as administrator?)");
        try
        {
            ThrowIfFailed(PawnIoNative.pawnio_load(handle, blob, (nuint)blob.Length), "load the LpcACPIEC module");
            return new PawnIoEcPorts(handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Returns the installed PawnIOLib version as "major.minor.patch".</summary>
    public static string GetLibraryVersion()
    {
        PawnIoNative.EnsureResolver();
        ThrowIfFailed(PawnIoNative.pawnio_version(out uint v), "query the PawnIO version");
        return $"{v >> 16}.{(v >> 8) & 0xFF}.{v & 0xFF}";
    }

    public byte ReadPort(ushort port)
    {
        _in1[0] = port;
        ThrowIfFailed(PawnIoNative.pawnio_execute(_handle, "ioctl_pio_read", _in1, 1, _out1, 1, out _), $"read port 0x{port:X2}");
        return (byte)_out1[0];
    }

    public void WritePort(ushort port, byte value)
    {
        _in2[0] = port;
        _in2[1] = value;
        ThrowIfFailed(PawnIoNative.pawnio_execute(_handle, "ioctl_pio_write", _in2, 2, null, 0, out _), $"write port 0x{port:X2}");
    }

    public void Dispose() => _handle.Dispose();

    private static byte[] LoadModuleBlob()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ModuleResource)
            ?? throw new InvalidOperationException($"Embedded resource '{ModuleResource}' is missing.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static void ThrowIfFailed(int hresult, string action)
    {
        if (hresult < 0)
            throw new PawnIoException($"Failed to {action}. HRESULT 0x{hresult:X8}.", Marshal.GetExceptionForHR(hresult));
    }

    internal sealed class PawnIoHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public PawnIoHandle() : base(ownsHandle: true) { }

        protected override bool ReleaseHandle() => PawnIoNative.pawnio_close(handle) >= 0;
    }

    private static class PawnIoNative
    {
        private const string Lib = "PawnIOLib.dll";
        private static int s_resolverSet;

        public static void EnsureResolver()
        {
            if (Interlocked.Exchange(ref s_resolverSet, 1) == 0)
                NativeLibrary.SetDllImportResolver(typeof(PawnIoNative).Assembly, Resolve);
        }

        private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (!string.Equals(name, Lib, StringComparison.OrdinalIgnoreCase))
                return IntPtr.Zero;

            string path = Path.Combine(FindInstallDirectory(), Lib);
            if (!File.Exists(path))
                throw new PawnIoException($"PawnIO is not installed ({path} not found). Install it from https://pawnio.eu/.");
            return NativeLibrary.Load(path);
        }

        private static string FindInstallDirectory()
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            if (key?.GetValue("InstallLocation") is string dir && dir.Length > 0)
                return dir;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO");
        }

        [DllImport(Lib, ExactSpelling = true)]
        public static extern int pawnio_version(out uint version);

        [DllImport(Lib, ExactSpelling = true)]
        public static extern int pawnio_open(out PawnIoHandle handle);

        [DllImport(Lib, ExactSpelling = true)]
        public static extern int pawnio_load(PawnIoHandle handle, byte[] blob, nuint size);

        [DllImport(Lib, ExactSpelling = true, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
        public static extern int pawnio_execute(
            PawnIoHandle handle, string name,
            ulong[] input, nuint inSize,
            ulong[]? output, nuint outSize,
            out nuint returnSize);

        [DllImport(Lib, ExactSpelling = true)]
        public static extern int pawnio_close(IntPtr handle);
    }
}

public sealed class PawnIoException(string message, Exception? inner = null) : Exception(message, inner);
