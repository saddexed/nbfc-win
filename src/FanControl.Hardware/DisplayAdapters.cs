using System.Runtime.InteropServices;

namespace FanControl.Hardware;

/// <summary>A display adapter as Plug and Play sees it. <see cref="Kind"/> is "nvidia", "amd", "intel" or "".</summary>
public sealed record DisplayAdapter(string Name, string Kind, DevicePowerState PowerState);

/// <summary>Device power state (D0 = on, D3 = off). Unknown if Windows didn't report one.</summary>
public enum DevicePowerState { Unknown = 0, D0 = 1, D1 = 2, D2 = 3, D3 = 4 }

/// <summary>
/// Lists display adapters and their current power state through SetupAPI. This asks Plug and Play, not the GPU
/// driver, so it doesn't wake a sleeping (D3) hybrid-graphics GPU.
/// </summary>
public static class DisplayAdapters
{
    private static readonly Guid DisplayClass = new("4d36e968-e325-11ce-bfc1-08002be10318");

    public static IReadOnlyList<DisplayAdapter> Enumerate()
    {
        var result = new List<DisplayAdapter>();
        var classGuid = DisplayClass;
        nint set = SetupDiGetClassDevsW(ref classGuid, 0, 0, DigcfPresent);
        if (set == InvalidHandle)
            return result;
        try
        {
            var info = new SpDevInfoData { CbSize = (uint)Marshal.SizeOf<SpDevInfoData>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref info); i++)
            {
                string? name = ReadString(set, ref info, SpdrpFriendlyName) ?? ReadString(set, ref info, SpdrpDeviceDesc);
                string? hardwareId = ReadString(set, ref info, SpdrpHardwareId);
                if (name is null)
                    continue;
                result.Add(new DisplayAdapter(name.Trim(), VendorKind(hardwareId), ParsePowerState(Read(set, ref info, SpdrpDevicePowerData))));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return result;
    }

    /// <summary>"nvidia", "amd" or "intel" from a PCI hardware id (<c>PCI\VEN_10DE&amp;DEV_25A2...</c>), else "".</summary>
    internal static string VendorKind(string? hardwareId)
    {
        if (hardwareId is null)
            return "";
        int at = hardwareId.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase);
        if (at < 0 || at + 8 > hardwareId.Length)
            return "";
        return hardwareId.Substring(at + 4, 4).ToUpperInvariant() switch
        {
            "10DE" => "nvidia",
            "1002" or "1022" => "amd",
            "8086" => "intel",
            _ => "",
        };
    }

    /// <summary>PD_MostRecentPowerState from a CM_POWER_DATA blob (second 32-bit field).</summary>
    internal static DevicePowerState ParsePowerState(byte[]? powerData)
    {
        if (powerData is not { Length: >= 8 })
            return DevicePowerState.Unknown;
        int state = BitConverter.ToInt32(powerData, 4);
        return state is >= 1 and <= 4 ? (DevicePowerState)state : DevicePowerState.Unknown;
    }

    private static string? ReadString(nint set, ref SpDevInfoData info, uint property)
    {
        // REG_SZ or REG_MULTI_SZ (hardware ids): the first string is enough.
        var bytes = Read(set, ref info, property);
        if (bytes is null || bytes.Length < 2)
            return null;
        string text = System.Text.Encoding.Unicode.GetString(bytes);
        int end = text.IndexOf('\0');
        text = end >= 0 ? text[..end] : text;
        return text.Length > 0 ? text : null;
    }

    private static byte[]? Read(nint set, ref SpDevInfoData info, uint property)
    {
        SetupDiGetDeviceRegistryPropertyW(set, ref info, property, out _, null, 0, out uint size);
        if (size == 0)
            return null;
        var buffer = new byte[size];
        return SetupDiGetDeviceRegistryPropertyW(set, ref info, property, out _, buffer, size, out _) ? buffer : null;
    }

    private const uint DigcfPresent = 0x2;
    private const uint SpdrpDeviceDesc = 0x0, SpdrpHardwareId = 0x1, SpdrpFriendlyName = 0xC, SpdrpDevicePowerData = 0x1E;
    private static readonly nint InvalidHandle = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public nint Reserved;
    }

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint SetupDiGetClassDevsW(ref Guid classGuid, nint enumerator, nint parent, uint flags);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(nint set, uint index, ref SpDevInfoData info);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(nint set, ref SpDevInfoData info, uint property,
        out uint regType, byte[]? buffer, uint size, out uint required);

    [DllImport("setupapi.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(nint set);
}
