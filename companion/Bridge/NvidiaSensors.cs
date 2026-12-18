// NVIDIA GPU memory and hot-spot temperatures through the signed PawnIO Nvidia module.
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareMonitor.Bridge;

public sealed class NvidiaSensors
{
    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint SPDRP_DEVICEDESC = 0x00000000;
    private const uint SPDRP_HARDWAREID = 0x00000001;
    private const uint SPDRP_LOCATION_INFORMATION = 0x0000000D;
    private const uint SPDRP_BUSNUMBER = 0x00000015;
    private const uint SPDRP_ADDRESS = 0x0000001C;

    private static readonly Guid GUID_DEVCLASS_DISPLAY = new(0x4d36e968, 0xe325, 0x11ce, 0xbf, 0xc1, 0x08, 0x00, 0x2b, 0xe1, 0x03, 0x18);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public UIntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        uint property, out uint propertyRegDataType, byte[] propertyBuffer, uint propertyBufferSize, out uint requiredSize);

    [DllImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    private readonly LowLevel _low;
    private readonly uint _bus;
    private readonly uint _device;
    private readonly uint _function;
    private readonly string _group;

    private NvidiaSensors(LowLevel low, uint bus, uint device, uint function, string name)
    {
        _low = low;
        _bus = bus;
        _device = device;
        _function = function;
        _group = $"dGPU [#0]: {name}";
    }

    public static NvidiaSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasNvidia) return null;
            Guid displayClass = GUID_DEVCLASS_DISPLAY;
            IntPtr set = SetupDiGetClassDevsW(ref displayClass, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return null;
            try
            {
                var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
                for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
                {
                    string hwid = GetString(set, ref data, SPDRP_HARDWAREID);
                    if (string.IsNullOrEmpty(hwid)) continue;
                    string first = hwid.Split('\0')[0];
                    if (!first.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = GetString(set, ref data, SPDRP_DEVICEDESC);
                    if (string.IsNullOrEmpty(name)) name = "NVIDIA GPU";
                    if (!TryGetBdf(set, ref data, out uint bus, out uint dev, out uint fn)) continue;
                    return new NvidiaSensors(low, bus, dev, fn, name);
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
        }
        catch
        {
            // ignore SetupAPI failures
        }
        return null;
    }

    private static string GetString(IntPtr set, ref SP_DEVINFO_DATA data, uint property)
    {
        byte[] buf = new byte[1024];
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, buf, (uint)buf.Length, out uint size)) return "";
        if (size == 0) return "";
        int n = (int)Math.Min(size, (uint)buf.Length);
        return Encoding.Unicode.GetString(buf, 0, n).TrimEnd('\0');
    }

    private static bool TryGetBdf(IntPtr set, ref SP_DEVINFO_DATA data, out uint bus, out uint device, out uint function)
    {
        bus = device = function = 0;
        string loc = GetString(set, ref data, SPDRP_LOCATION_INFORMATION);
        if (!string.IsNullOrEmpty(loc))
        {
            int bi = loc.IndexOf("bus ", StringComparison.OrdinalIgnoreCase);
            int di = loc.IndexOf("device ", StringComparison.OrdinalIgnoreCase);
            int fi = loc.IndexOf("function ", StringComparison.OrdinalIgnoreCase);
            if (bi >= 0 && di >= 0 && fi >= 0)
            {
                if (uint.TryParse(loc.Substring(bi + 4).Trim().Split(',')[0], out bus)
                    && uint.TryParse(loc.Substring(di + 7).Trim().Split(',')[0], out device)
                    && uint.TryParse(loc.Substring(fi + 9).Trim().Split(',')[0], out function))
                {
                    return true;
                }
            }
        }
        // Fallback: SPDRP_BUSNUMBER and SPDRP_ADDRESS (device in high word, function in low word).
        byte[] buf = new byte[4];
        if (SetupDiGetDeviceRegistryPropertyW(set, ref data, SPDRP_BUSNUMBER, out _, buf, 4, out uint size) && size >= 4)
        {
            bus = BitConverter.ToUInt32(buf, 0);
            if (SetupDiGetDeviceRegistryPropertyW(set, ref data, SPDRP_ADDRESS, out _, buf, 4, out size) && size >= 4)
            {
                uint addr = BitConverter.ToUInt32(buf, 0);
                device = (addr >> 16) & 0xFFFF;
                function = addr & 0xFFFF;
                return true;
            }
        }
        return false;
    }

    public void Read(Sink sink)
    {
        try
        {
            long[] mem = _low.NvidiaMemoryTemperatures(_bus, _device, _function);
            if (mem != null && mem.Length >= 50 && mem[1] == 48)
            {
                double max = double.NaN;
                int count = 0;
                for (int i = 0; i < 48; i++)
                {
                    int raw = unchecked((int)mem[i + 2]);
                    if (raw == int.MinValue) continue;
                    if (raw < -40 || raw > 150) continue;
                    count++;
                    sink.Add(_group, FormattableString.Invariant($"GPU Memory #{count}"), "\u00B0C", raw);
                    if (double.IsNaN(max) || raw > max) max = raw;
                }
                if (!double.IsNaN(max)) sink.Add(_group, "GPU Memory Junction Temperature", "\u00B0C", max);
            }

            long[] thermal = _low.NvidiaThermalRegisters(_bus, _device, _function);
            if (thermal != null && thermal.Length >= 6)
            {
                double max = double.NaN;
                for (int i = 0; i < 6; i++)
                {
                    uint raw = unchecked((uint)thermal[i]);
                    if ((raw & (1u << 30)) == 0) continue;
                    double temp = (raw & 0xFFFF) / 256.0;
                    if (temp < -40.0 || temp > 150.0) continue;
                    sink.Add(_group, FormattableString.Invariant($"GPU Hot Spot #{i + 1}"), "\u00B0C", temp);
                    if (double.IsNaN(max) || temp > max) max = temp;
                }
                if (!double.IsNaN(max)) sink.Add(_group, "GPU Hot Spot Temperature", "\u00B0C", max);
            }
        }
        catch
        {
            // never throw out of Read
        }
    }
}
