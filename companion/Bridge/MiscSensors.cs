// Port of bridge/misc.rs (windows-bridge/{SystemSensors,NuvotonSensors,DimmSensors}.cs).
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareMonitor.Bridge;

// ── Win32 FFI ────────────────────────────────────────────────────────────────

internal static class MiscNative
{
    public const int HKEY_LOCAL_MACHINE = unchecked((int)0x80000002);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    public static extern int RegGetValueW(UIntPtr hkey, string lpSubkey, string lpValue, uint dwFlags, IntPtr pdwType,
        byte[] pvData, ref uint pcbData);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [DllImport("kernel32.dll")]
    public static extern uint GetSystemFirmwareTable(uint signature, uint tableId, byte[] buffer, uint size);

    [DllImport("psapi.dll")]
    public static extern int GetPerformanceInfo(ref PerformanceInformation p, uint cb);

    [DllImport("ntdll.dll")]
    public static extern int NtQuerySystemInformation(int infoClass, byte[] buf, uint len, out uint ret);

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr EvtQuery(IntPtr session, string path, string query, int flags);

    [DllImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EvtNext(IntPtr resultSet, int arraySize, IntPtr[] events, uint timeout, int flags, out int returned);

    [DllImport("wevtapi.dll")]
    public static extern int EvtClose(IntPtr obj);

    [DllImport("iphlpapi.dll")]
    public static extern uint GetIfTable2(out IntPtr table);

    [DllImport("iphlpapi.dll")]
    public static extern void FreeMibTable(IntPtr table);

    private static readonly UIntPtr HKLM = unchecked((UIntPtr)0xFFFF_FFFF_8000_0002UL);

    public static string RegString(string path, string name)
    {
        uint flags = 0x0000_0002 | 0x0000_0004; // RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ
        int cap = 2048;
        byte[] buf = new byte[cap * 2];
        uint size = (uint)buf.Length;
        int rc = RegGetValueW(HKLM, path, name, flags, IntPtr.Zero, buf, ref size);
        if (rc != 0) return "";
        int n = Math.Min((int)(size / 2), cap);
        string s = Encoding.Unicode.GetString(buf, 0, n * 2);
        return s.TrimEnd('\0');
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct MemoryStatusEx
{
    public uint dwLength;
    public uint dwMemoryLoad;
    public ulong ullTotalPhys;
    public ulong ullAvailPhys;
    public ulong ullTotalPageFile;
    public ulong ullAvailPageFile;
    public ulong ullTotalVirtual;
    public ulong ullAvailVirtual;
    public ulong ullAvailExtendedVirtual;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PerformanceInformation
{
    public uint cb;
    public UIntPtr commit_total;
    public UIntPtr commit_limit;
    public UIntPtr commit_peak;
    public UIntPtr physical_total;
    public UIntPtr physical_available;
    public UIntPtr system_cache;
    public UIntPtr kernel_total;
    public UIntPtr kernel_paged;
    public UIntPtr kernel_nonpaged;
    public UIntPtr page_size;
    public uint handle_count;
    public uint process_count;
    public uint thread_count;
}

internal static class MiscSensorsHelpers
{
    public static string BoardVendorShort()
    {
        string v = MiscNative.RegString("HARDWARE\\DESCRIPTION\\System\\BIOS", "BaseBoardManufacturer");
        if (v.ToUpperInvariant().Contains("ASUS")) return "ASUS";
        int comma = v.IndexOf(',');
        if (comma > 0) v = v.Substring(0, comma);
        return v.Trim();
    }

    public static string BoardProduct()
    {
        return MiscNative.RegString("HARDWARE\\DESCRIPTION\\System\\BIOS", "BaseBoardProduct").Trim();
    }

    public static string BoardFullName()
    {
        string vendor = BoardVendorShort();
        string product = BoardProduct();
        if (product.Length == 0) return vendor;
        if (vendor.Length == 0) return product;
        if (product.ToUpperInvariant().StartsWith(vendor.ToUpperInvariant(), StringComparison.Ordinal)) return product;
        return vendor + " " + product;
    }

    public static string SystemGroup()
    {
        string vendor = BoardVendorShort();
        if (vendor.Length == 0) vendor = "PC";
        return $"System: {vendor} ";
    }
}

// ── SystemSensors: memory, page file, network, WHEA and RTSS sensors ─────────

public sealed class SystemSensors
{
    private const int ROW_GUID_OFFSET = 12;
    private const int ROW_ALIAS_OFFSET = 28;
    private const int ROW_DESCRIPTION_OFFSET = 542;
    private const int ROW_TYPE_OFFSET = 1128;
    private const int ROW_OPER_STATUS_OFFSET = 1156;
    private const int ROW_TRANSMIT_LINK_SPEED_OFFSET = 1192;
    private const int ROW_RECEIVE_LINK_SPEED_OFFSET = 1200;
    private const int ROW_IN_OCTETS_OFFSET = 1208;
    private const int ROW_IN_DISCARDS_OFFSET = 1232;
    private const int ROW_IN_ERRORS_OFFSET = 1240;
    private const int ROW_OUT_OCTETS_OFFSET = 1280;
    private const int ROW_OUT_DISCARDS_OFFSET = 1304;
    private const int ROW_OUT_ERRORS_OFFSET = 1312;
    private const int ROW_SIZE = 1352;
    private const int IF_TYPE_ETHERNET_CSMACD = 6;
    private const int IF_OPER_STATUS_UP = 1;

    private sealed class NetState
    {
        public long BytesRx;
        public long BytesTx;
        public double Time;
    }

    private readonly Stopwatch _start = Stopwatch.StartNew();
    private readonly Dictionary<string, NetState> _netPrev = new();
    private long _wheaBaseline = -1;
    private long _wheaCount;
    private double _wheaTime = -100.0;

    public SystemSensors()
    {
    }

    public void Read(Sink sink, RtssSample rtss)
    {
        try
        {
            ReadMemory(sink);
            ReadNetwork(sink);
            ReadWhea(sink);
            ReadRtss(sink, rtss);
        }
        catch
        {
            // never throw out of Read
        }
    }

    private unsafe void ReadNetwork(Sink sink)
    {
        double now = _start.Elapsed.TotalSeconds;
        if (MiscNative.GetIfTable2(out IntPtr table) != 0 || table == IntPtr.Zero) return;
        try
        {
            byte* b = (byte*)table.ToPointer();
            long count = *(long*)b;
            if (count < 0 || count > 4096) return;
            for (long i = 0; i < count; i++)
            {
                long rowOff = 8 + i * ROW_SIZE;
                byte* row = b + rowOff;
                int ifType = *(int*)(row + ROW_TYPE_OFFSET);
                int oper = *(int*)(row + ROW_OPER_STATUS_OFFSET);
                if (ifType != IF_TYPE_ETHERNET_CSMACD || oper != IF_OPER_STATUS_UP) continue;
                // Guid in "B" format: {XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX}, upper case.
                uint d1 = *(uint*)(row + ROW_GUID_OFFSET);
                ushort d2 = *(ushort*)(row + ROW_GUID_OFFSET + 4);
                ushort d3 = *(ushort*)(row + ROW_GUID_OFFSET + 6);
                byte* d4 = row + ROW_GUID_OFFSET + 8;
                ushort d4_1 = (ushort)((d4[0] << 8) | d4[1]);
                ulong d4_2 = ((ulong)d4[2] << 40) | ((ulong)d4[3] << 32) | ((ulong)d4[4] << 24) |
                             ((ulong)d4[5] << 16) | ((ulong)d4[6] << 8) | d4[7];
                string guid = string.Create(CultureInfo.InvariantCulture, $"{{{d1:X8}-{d2:X4}-{d3:X4}-{d4_1:X4}-{d4_2:X12}}}");
                string key = "SYSTEM\\CurrentControlSet\\Control\\Network\\{4d36e972-e325-11ce-bfc1-08002be10318}\\" + guid + "\\Connection";
                string pnp = MiscNative.RegString(key, "PnpInstanceID");
                if (pnp.Length == 0 || !pnp.ToUpperInvariant().StartsWith("PCI\\", StringComparison.Ordinal)) continue;
                string conn = MiscNative.RegString(key, "Name");
                if (conn.Length == 0)
                {
                    // Alias is an inline UTF-16 buffer inside the row, not a pointer.
                    conn = Marshal.PtrToStringUni(IntPtr.Add(table, (int)rowOff + ROW_ALIAS_OFFSET)) ?? "";
                    if (conn.Length == 0) conn = "Ethernet";
                }
                string desc = Marshal.PtrToStringUni(IntPtr.Add(table, (int)rowOff + ROW_DESCRIPTION_OFFSET)) ?? "";

                long rx = *(long*)(row + ROW_IN_OCTETS_OFFSET);
                long tx = *(long*)(row + ROW_OUT_OCTETS_OFFSET);
                if (rx < 0 || tx < 0) continue;

                double rateRx = 0.0;
                double rateTx = 0.0;
                if (_netPrev.TryGetValue(guid, out NetState prev))
                {
                    double dt = now - prev.Time;
                    if (dt > 0.05)
                    {
                        rateRx = Math.Max(rx - prev.BytesRx, 0) / dt / 1024.0;
                        rateTx = Math.Max(tx - prev.BytesTx, 0) / dt / 1024.0;
                    }
                    prev.BytesRx = rx;
                    prev.BytesTx = tx;
                    prev.Time = now;
                }
                else
                {
                    _netPrev[guid] = new NetState { BytesRx = rx, BytesTx = tx, Time = now };
                }

                string chip = pnp.ToUpperInvariant().Contains("VEN_10EC&DEV_8125", StringComparison.Ordinal)
                    ? "RealTek Semiconductor RTL8125 Gaming 2.5GbE Family Ethernet Controller"
                    : desc;
                string group = $"Network: {chip} - {conn}";
                sink.Add(group, "Total DL", "MB", rx / 1048576.0);
                sink.Add(group, "Total UP", "MB", tx / 1048576.0);
                sink.Add(group, "Current DL rate", "KB/s", rateRx);
                sink.Add(group, "Current UP rate", "KB/s", rateTx);

                ulong txLink = *(ulong*)(row + ROW_TRANSMIT_LINK_SPEED_OFFSET);
                ulong rxLink = *(ulong*)(row + ROW_RECEIVE_LINK_SPEED_OFFSET);
                if (txLink > 0 && txLink < 1_000_000_000_000)
                {
                    sink.Add(group, "Link Speed", "Mbps", txLink / 1_000_000.0);
                    double util = (rateRx + rateTx) * 1024.0 * 8.0 * 100.0 / txLink;
                    sink.Add(group, "Network Utilization", "%", Math.Clamp(util, 0.0, 100.0));
                }
                if (rxLink > 0 && rxLink < 1_000_000_000_000)
                {
                    sink.Add(group, "Receive Link Speed", "Mbps", rxLink / 1_000_000.0);
                }
                sink.Add(group, "In Discards", "", *(ulong*)(row + ROW_IN_DISCARDS_OFFSET));
                sink.Add(group, "Out Discards", "", *(ulong*)(row + ROW_OUT_DISCARDS_OFFSET));
                sink.Add(group, "In Errors", "", *(ulong*)(row + ROW_IN_ERRORS_OFFSET));
                sink.Add(group, "Out Errors", "", *(ulong*)(row + ROW_OUT_ERRORS_OFFSET));
            }
        }
        finally
        {
            MiscNative.FreeMibTable(table);
        }
    }

    private void ReadWhea(Sink sink)
    {
        double now = _start.Elapsed.TotalSeconds;
        if (now - _wheaTime > 5.0)
        {
            _wheaTime = now;
            long c = CountWheaErrors();
            if (_wheaBaseline < 0) _wheaBaseline = c;
            _wheaCount = Math.Max(c - _wheaBaseline, 0);
        }
        sink.Add("Windows Hardware Errors (WHEA)", "Total Errors", "", _wheaCount);
    }

    private static long CountWheaErrors()
    {
        const int EVT_QUERY_CHANNEL_PATH = 0x1;
        const int EVT_QUERY_FORWARD_DIRECTION = 0x100;
        IntPtr q = MiscNative.EvtQuery(IntPtr.Zero, "Microsoft-Windows-Kernel-WHEA/Errors", null,
            EVT_QUERY_CHANNEL_PATH | EVT_QUERY_FORWARD_DIRECTION);
        if (q == IntPtr.Zero) return 0;
        try
        {
            var batch = new IntPtr[64];
            long count = 0;
            while (true)
            {
                if (!MiscNative.EvtNext(q, 64, batch, uint.MaxValue, 0, out int got) || got <= 0) break;
                for (int i = 0; i < got; i++) MiscNative.EvtClose(batch[i]);
                count += got;
            }
            return count;
        }
        finally
        {
            MiscNative.EvtClose(q);
        }
    }

    private static void ReadRtss(Sink sink, RtssSample rtss)
    {
        double fps = 0.0;
        double low1 = 0.0;
        double frameMs = 0.0;
        if (rtss != null && rtss.Active)
        {
            fps = rtss.Fps;
            low1 = rtss.Low1Fps;
            frameMs = rtss.FrameTimeMs;
        }
        sink.Add("RTSS", "Framerate", "FPS", fps);
        sink.Add("RTSS", "Framerate 1% Low", "FPS", low1);
        sink.Add("RTSS", "Framerate 0.1% Low", "FPS", 0.0);
        sink.Add("RTSS", "Frame Time", "ms", frameMs);
    }

    private static void ReadMemory(Sink sink)
    {
        PerformanceInformation pi = default;
        pi.cb = (uint)Marshal.SizeOf<PerformanceInformation>();
        bool havePi = MiscNative.GetPerformanceInfo(ref pi, pi.cb) != 0;
        double pageSize = havePi ? (double)pi.page_size.ToUInt64() : 4096.0;

        MemoryStatusEx ms = default;
        ms.dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>();
        if (!MiscNative.GlobalMemoryStatusEx(ref ms)) return;

        double totalMb = ms.ullTotalPhys / 1048576.0;
        double availMb = ms.ullAvailPhys / 1048576.0;
        double usedMb = totalMb - availMb;
        if (totalMb <= 0.0) return;

        (double pfTotalMb, double pfUsedMb) = PageFileInfo(pageSize);

        double commitTotalMb = 0.0;
        double commitLimitMb = 0.0;
        if (havePi)
        {
            commitTotalMb = pi.commit_total.ToUInt64() * pageSize / 1048576.0;
            commitLimitMb = pi.commit_limit.ToUInt64() * pageSize / 1048576.0;
        }

        string group = MiscSensorsHelpers.SystemGroup();
        sink.Add(group, "Virtual Memory Committed", "MB", commitTotalMb);
        sink.Add(group, "Virtual Memory Available", "MB", Math.Max(commitLimitMb - commitTotalMb, 0.0));
        sink.Add(group, "Virtual Memory Load", "%", commitLimitMb > 0.0 ? commitTotalMb * 100.0 / commitLimitMb : 0.0);
        sink.Add(group, "Physical Memory Used", "MB", usedMb);
        sink.Add(group, "Physical Memory Available", "MB", availMb);
        sink.Add(group, "Physical Memory Load", "%", usedMb * 100.0 / totalMb);
        sink.Add(group, "Page File Usage", "%", pfTotalMb > 0.0 ? pfUsedMb * 100.0 / pfTotalMb : 0.0);
        sink.Add(group, "Page File Total", "MB", pfTotalMb);
        sink.Add(group, "Page File Used", "MB", pfUsedMb);
    }

    private static (double, double) PageFileInfo(double pageSize)
    {
        double totalMb = 0.0;
        double usedMb = 0.0;
        const int size = 65536;
        byte[] buf = new byte[size];
        int status = MiscNative.NtQuerySystemInformation(18, buf, size, out _);
        if (status != 0) return (0.0, 0.0);
        int offset = 0;
        for (int i = 0; i < 64; i++)
        {
            if (offset + 32 > size) break;
            int next = BitConverter.ToInt32(buf, offset);
            uint total = BitConverter.ToUInt32(buf, offset + 4);
            uint inUse = BitConverter.ToUInt32(buf, offset + 8);
            totalMb += total * pageSize / 1048576.0;
            usedMb += inUse * pageSize / 1048576.0;
            if (next <= 0) break;
            offset += next;
        }
        return (totalMb, usedMb);
    }
}

// ── NuvotonSensors: NCT6799D Super I/O fans, PWM, voltages and temperatures ──

public sealed class NuvotonSensors
{
    private readonly LowLevel _low;
    private readonly string _group;
    private bool _ready;
    private int _hwmBase;
    private int _chipId;
    private bool _is6799D;

    private NuvotonSensors(LowLevel low, string group)
    {
        _low = low;
        _group = group;
    }

    private static string ChipName(int id)
    {
        return id switch
        {
            0xB470 => "NCT6771F",
            0xC330 => "NCT6776F",
            0xC560 => "NCT6779D",
            0xC803 => "NCT6791D",
            0xC911 => "NCT6792D",
            0xC913 => "NCT6792DA",
            0xD121 => "NCT6793D",
            0xD352 => "NCT6795D",
            0xD423 => "NCT6796D",
            0xD42A => "NCT6796DR",
            0xD451 => "NCT6797D",
            0xD42B => "NCT6798D",
            0xD802 => "NCT6799D",
            0xD806 => "NCT6701D",
            _ => null,
        };
    }

    public static NuvotonSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasLpc) return null;
            var probe = new NuvotonSensors(low, "");
            if (!probe.Init()) return null;
            string board = MiscSensorsHelpers.BoardFullName();
            string name = ChipName(probe._chipId) ?? "Nuvoton";
            string group = $"{(board.Length == 0 ? "Board" : board)} (Nuvoton {name})";
            return new NuvotonSensors(low, group)
            {
                _ready = true,
                _hwmBase = probe._hwmBase,
                _chipId = probe._chipId,
                _is6799D = probe._is6799D,
            };
        }
        catch
        {
            return null;
        }
    }

    private bool PioOut(int port, int value)
    {
        return _low.LpcCall("ioctl_pio_outb", new long[] { port, value }, 0) != null;
    }

    private int? PioIn(int port)
    {
        long[] o = _low.LpcCall("ioctl_pio_inb", new long[] { port }, 1);
        if (o == null) return null;
        return (int)((o.Length > 0 ? o[0] : 0) & 0xFF);
    }

    private bool Init()
    {
        if (!_low.HasLpc) return false;
        for (long slot = 0; slot < 2; slot++)
        {
            int idxPort = slot == 0 ? 0x2E : 0x4E;
            if (_low.LpcCall("ioctl_select_slot", new long[] { slot }, 0) == null) continue;
            PioOut(idxPort, 0x87);
            PioOut(idxPort, 0x87);
            long[] idv = _low.LpcCall("ioctl_superio_inb", new long[] { 0x20 }, 1);
            if (idv == null)
            {
                PioOut(idxPort, 0xAA);
                continue;
            }
            int hi = (int)(idv[0] & 0xFF);
            long[] lov = _low.LpcCall("ioctl_superio_inb", new long[] { 0x21 }, 1);
            int lo = lov != null ? (int)(lov[0] & 0xFF) : 0;
            int id = (hi << 8) | lo;
            if (ChipName(id) != null)
            {
                if (_low.LpcCall("ioctl_find_bars", Array.Empty<long>(), 0) == null)
                {
                    PioOut(idxPort, 0xAA);
                    continue;
                }
                _low.LpcCall("ioctl_superio_outb", new long[] { 0x07, 0x0B }, 0);
                long[] a1v = _low.LpcCall("ioctl_superio_inw", new long[] { 0x60 }, 1);
                int a1 = a1v != null ? (int)(a1v[0] & 0xFFFF) : 0;
                long[] a2v = _low.LpcCall("ioctl_superio_inw", new long[] { 0x60 }, 1);
                int a2 = a2v != null ? (int)(a2v[0] & 0xFFFF) : 0;
                bool lockable = id is 0xC803 or 0xC911 or 0xC913 or 0xD121 or 0xD352 or 0xD423 or 0xD42A or 0xD451 or 0xD42B or 0xD802 or 0xD806;
                if (lockable)
                {
                    long[] optv = _low.LpcCall("ioctl_superio_inb", new long[] { 0x28 }, 1);
                    int opt = optv != null ? (int)(optv[0] & 0xFF) : 0;
                    if ((opt & 0x10) != 0)
                    {
                        _low.LpcCall("ioctl_superio_outb", new long[] { 0x28, opt & ~0x10 }, 0);
                    }
                }
                PioOut(idxPort, 0xAA);
                if (a1 == a2 && a1 >= 0x100 && (a1 & 0xF007) == 0)
                {
                    _hwmBase = a1;
                    _chipId = id;
                    _is6799D = id == 0xD802;
                    _ready = true;
                    return true;
                }
                return false;
            }
            PioOut(idxPort, 0xAA);
        }
        return false;
    }

    private int ReadBanked(int bank, int reg)
    {
        if (!_ready) return -1;
        int index = _hwmBase + 5;
        int data = _hwmBase + 6;
        if (!PioOut(index, 0x4E)) return -1;
        if (!PioOut(data, bank)) return -1;
        if (!PioOut(index, reg)) return -1;
        int? v = PioIn(data);
        return v ?? -1;
    }

    private void AddTemp(Sink sink, int reg, string label)
    {
        int raw = ReadBanked(4, reg);
        if (raw < 0 || raw == 0xFF) return;
        double t = (sbyte)(byte)raw;
        if (t > -55.0 && t < 125.0) sink.Add(_group, label, "\u00B0C", t);
    }

    private void AddVolt(Sink sink, int reg, string label, double gain)
    {
        int raw = ReadBanked(4, reg);
        if (raw <= 0) return;
        sink.Add(_group, label, "V", raw * gain);
    }

    public void Read(Sink sink, double packageTemp, double socVoltage)
    {
        try
        {
            if (!_ready) return;
            if (_is6799D) Read6799D(sink, packageTemp, socVoltage);
            else ReadGeneric(sink, packageTemp);
        }
        catch
        {
            // never throw out of Read
        }
    }

    private void ReadGeneric(Sink sink, double packageTemp)
    {
        bool is6779Plus = _chipId != 0xB470 && _chipId != 0xC330;
        // Fans: bank 4 0x4B0..0x4BA, 0x4CC on NCT6779D and newer; bank 0 0x656..0x65E on NCT6771F/6776F.
        int[] fanRegs = { 0xB0, 0xB2, 0xB4, 0xB6, 0xB8, 0xBA, 0xCC };
        for (int i = 0; i < fanRegs.Length; i++)
        {
            int count;
            if (is6779Plus)
            {
                int hi = ReadBanked(4, fanRegs[i]);
                int lo = ReadBanked(4, fanRegs[i] + 1);
                if (hi < 0 || lo < 0) continue;
                count = (hi << 5) | (lo & 0x1F);
            }
            else
            {
                if (i >= 5) continue;
                int hi = ReadBanked(6, 0x56 + i * 2);
                int lo = ReadBanked(6, 0x57 + i * 2);
                if (hi < 0 || lo < 0) continue;
                int rpmOld = (hi << 8) | lo;
                sink.Add(_group, FormattableString.Invariant($"Fan #{i + 1}"), "RPM", rpmOld > 165 ? rpmOld : 0);
                continue;
            }
            double rpm = count >= 0x15 && count < 0x1FFF ? 1350000.0 / count : 0.0;
            sink.Add(_group, FormattableString.Invariant($"Fan #{i + 1}"), "RPM", rpm);
        }

        // Fan PWM output duty (0-255 -> %).
        bool latePwm = _chipId == 0xD451 || _chipId == 0xD42B || _chipId == 0xD802;
        (int bank, int reg)[] pwmRegs = latePwm
            ? new[] { (0, 0x01), (0, 0x03), (0, 0x11), (0, 0x13), (0, 0x15), (0x0A, 0x09), (0x0B, 0x09) }
            : new[] { (0, 0x01), (0, 0x03), (0, 0x11), (0, 0x13), (0, 0x15), (0, 0x17), (0, 0x29) };
        int pwmCount = is6779Plus ? pwmRegs.Length : 3;
        for (int i = 0; i < pwmCount; i++)
        {
            int raw = ReadBanked(pwmRegs[i].bank, pwmRegs[i].reg);
            if (raw < 0) continue;
            sink.Add(_group, FormattableString.Invariant($"Fan #{i + 1} PWM"), "%", raw * 100.0 / 255.0);
        }

        // Analog voltage inputs, 8 mV per step.
        int vbatControl = ReadBanked(0, 0x5D);
        if (is6779Plus)
        {
            for (int i = 0; i < 16; i++)
            {
                int raw = ReadBanked(4, 0x80 + i);
                if (raw <= 0) continue;
                if (i == 8 && (vbatControl & 0x01) == 0) continue;
                sink.Add(_group, FormattableString.Invariant($"VIN{i}"), "V", raw * 0.008);
            }
        }
        else
        {
            for (int i = 0; i < 7; i++)
            {
                int raw = ReadBanked(0, 0x20 + i);
                if (raw > 0) sink.Add(_group, FormattableString.Invariant($"VIN{i}"), "V", raw * 0.008);
            }
            int v50 = ReadBanked(5, 0x50);
            if (v50 > 0) sink.Add(_group, "VIN7", "V", v50 * 0.008);
            if ((vbatControl & 0x01) != 0)
            {
                int vbat = ReadBanked(5, 0x51);
                if (vbat > 0) sink.Add(_group, "VIN8", "V", vbat * 0.008);
            }
        }

        // Temperature registers: 8-bit integer plus half-degree bit.
        (int reg, int half)[] tempRegs =
        {
            (0x73, 0x74), (0x75, 0x76), (0x77, 0x78), (0x79, 0x7A),
            (0x7B, 0x7C), (0x7D, 0x7E), (0xA0, 0x9E),
        };
        for (int i = 0; i < tempRegs.Length; i++)
        {
            int bank = i == tempRegs.Length - 1 ? 4 : 0;
            int hi = ReadBanked(bank, tempRegs[i].reg);
            int lo = ReadBanked(bank, tempRegs[i].half);
            if (hi < 0 || hi == 0xFF) continue;
            if (lo < 0) lo = 0;
            int v = ((sbyte)(byte)hi << 1) | ((lo >> 7) & 1);
            double t = v * 0.5;
            if (t > -55.0 && t < 125.0) sink.Add(_group, FormattableString.Invariant($"Temperature #{i + 1}"), "\u00B0C", t);
        }

        if (packageTemp > 0.0) sink.Add(_group, "CPU Package", "\u00B0C", packageTemp);
    }

    private void Read6799D(Sink sink, double packageTemp, double socVoltage)
    {
        try
        {
            // Fans 1-4, 5-6 and the AIO pump header.
            int[] fanRegs = { 0xB0, 0xB2, 0xB4, 0xB6, 0xB8, 0xBA, 0xCC };
            string[] fanNames = { "CPU", "Chassis1", "Chassis2", "Chassis3", "Fan #5", "Fan #6", "AIO Pump" };
            for (int i = 0; i < fanRegs.Length; i++)
            {
                int hi = ReadBanked(4, fanRegs[i]);
                int lo = ReadBanked(4, fanRegs[i] + 1);
                if (hi < 0 || lo < 0) continue;
                int count = (hi << 5) | (lo & 0x1F);
                double rpm = count >= 0x15 && count < 0x1FFF ? 1350000.0 / count : 0.0;
                sink.Add(_group, fanNames[i], "RPM", rpm);
            }

            // Fan PWM output duty (0-255 -> %).
            (int bank, int reg)[] pwmRegs =
            {
                (0, 0x01), (0, 0x03), (0, 0x11), (0, 0x13), (0, 0x15), (0x0A, 0x09), (0x0B, 0x09),
            };
            string[] pwmNames =
            {
                "CPU Fan PWM", "Chassis1 Fan PWM", "Chassis2 Fan PWM", "Chassis3 Fan PWM",
                "Fan #5 PWM", "Fan #6 PWM", "AIO Pump PWM",
            };
            for (int i = 0; i < pwmRegs.Length; i++)
            {
                int raw = ReadBanked(pwmRegs[i].bank, pwmRegs[i].reg);
                if (raw < 0) continue;
                sink.Add(_group, pwmNames[i], "%", raw * 100.0 / 255.0);
            }

            // All 16 analog voltage inputs of the NCT6799D.
            AddVolt(sink, 0x80, "Vcore", 0.008);
            AddVolt(sink, 0x81, "VIN3", 0.008);
            AddVolt(sink, 0x82, "AVSB", 0.016);
            AddVolt(sink, 0x83, "3VCC", 0.016);
            AddVolt(sink, 0x84, "VTT", 0.008);
            AddVolt(sink, 0x85, "VIN8", 0.008);
            AddVolt(sink, 0x86, "VIN4", 0.008);
            AddVolt(sink, 0x87, "3VSB", 0.016);
            AddVolt(sink, 0x88, "VBAT", 0.016);
            AddVolt(sink, 0x89, "+12V", 0.06);
            AddVolt(sink, 0x8A, "+5V", 0.0568);
            AddVolt(sink, 0x8B, "VIN6", 0.008);
            AddVolt(sink, 0x8C, "CPU VDDIO / MC", 0.008);
            AddVolt(sink, 0x8D, "VIN9", 0.008);
            AddVolt(sink, 0x8E, "VIN7", 0.008);
            int rawStandby = ReadBanked(4, 0x8F);
            if (rawStandby > 0)
            {
                double standby = rawStandby * 0.008 * 34.0 / 18.0;
                sink.Add(_group, "1.8V Standby", "V", standby);
                sink.Add(_group, "VHIF", "V", standby);
            }
            if (socVoltage > 0.1) sink.Add(_group, "CPU SOC", "V", socVoltage);

            // Direct temperature registers bank 4 0x90-0x95 (one byte each, signed).
            AddTemp(sink, 0x90, "Motherboard");
            AddTemp(sink, 0x91, "Temperature #1");
            AddTemp(sink, 0x92, "Temperature #3");
            AddTemp(sink, 0x93, "Temperature #4");
            AddTemp(sink, 0x94, "Temperature #5");
            AddTemp(sink, 0x95, "Temperature #6");

            // Source-selected temperature register 0x27 (currently SMBus master 0 on this board).
            int raw0 = ReadBanked(0, 0x27);
            if (raw0 >= 0 && raw0 != 0xFF)
            {
                double t0 = (sbyte)(byte)raw0;
                if (t0 > -55.0 && t0 < 125.0) sink.Add(_group, "Temperature #0", "\u00B0C", t0);
            }

            // HWiNFO shows the CPU package temperature and TSI0 in the board group too.
            if (packageTemp > 0.0)
            {
                sink.Add(_group, "CPU Package", "\u00B0C", packageTemp);
                sink.Add(_group, "TSI0 (CPU)", "\u00B0C", packageTemp);
            }
        }
        catch
        {
            // never throw out of Read
        }
    }
}

// ── DimmSensors: DDR5 SPD hub temperature and PMIC values over SMBus ─────────

public sealed class DimmSensors
{
    private sealed class PmicState
    {
        public double Time = -100.0;
        public double Vdd = double.NaN;
        public double Vddq = double.NaN;
        public double Vpp = double.NaN;
        public double Vout18 = double.NaN;
        public double Vout10 = double.NaN;
        public double Vin = double.NaN;
        public double TotalPower = double.NaN;
        public int HighTemp;
        public int OverVolt;
        public int UnderVolt;
        public bool FlagsValid;
    }

    private sealed class SmbiosModule
    {
        public string Bank = "";
        public string Locator = "";
        public string Manufacturer = "";
        public string PartNumber = "";
    }

    private readonly LowLevel _low;
    private List<SmbiosModule> _modules = new();
    private bool _modulesLoaded;
    private readonly Dictionary<byte, PmicState> _pmicStates = new();
    private readonly Stopwatch _start = Stopwatch.StartNew();

    private DimmSensors(LowLevel low)
    {
        _low = low;
    }

    public static DimmSensors Create(LowLevel low)
    {
        return low == null ? null : new DimmSensors(low);
    }

    private double Now() => _start.Elapsed.TotalSeconds;

    public void Read(Sink sink)
    {
        try
        {
            if (!_low.HasSmbus) return;
            if (!_modulesLoaded)
            {
                _modules = SmbiosReadDdr5Modules();
                _modulesLoaded = true;
            }
            var addrs = new List<byte>();
            var words = new List<ushort>();
            for (byte addr = 0x50; addr <= 0x57; addr++)
            {
                ushort? w = _low.SmbusReadWord(addr, 0x31);
                if (!w.HasValue) continue;
                byte? b = _low.SmbusReadByte(addr, 0x02);
                if (!b.HasValue || b.Value != 0x12) continue;
                addrs.Add(addr);
                words.Add(w.Value);
            }

            double now = Now();
            int refreshAddr = -1;
            double oldest = double.MaxValue;
            for (int i = 0; i < addrs.Count; i++)
            {
                byte addr = addrs[i];
                int index = addr - 0x50;
                string group = BuildGroup(index, i);
                int raw = words[i] & 0x7FF;
                if ((raw & 0x400) != 0) raw -= 0x800;
                double temp = raw * 0.0625;
                if (temp >= -40.0 && temp <= 125.0) sink.Add(group, "SPD Hub Temperature", "\u00B0C", temp);

                // JEDEC: PMIC 0x48-0x4F shares the SPD hub low address bits.
                int pmicAddr = addr - 8;
                int pmicIndex = -1;
                for (int a = 0; a < 8; a++)
                {
                    if (pmicAddr == 0x48 + a)
                    {
                        pmicIndex = a;
                        break;
                    }
                }
                if (pmicIndex < 0) continue;
                if (!PmicPresent((byte)pmicAddr)) continue;
                if (!_pmicStates.TryGetValue(addr, out PmicState state))
                {
                    state = new PmicState();
                    _pmicStates[addr] = state;
                }
                double age = now - state.Time;
                if (age >= 0.9 && state.Time < oldest)
                {
                    oldest = state.Time;
                    refreshAddr = pmicIndex;
                }
            }

            // Refresh one PMIC per read cycle to keep SMBus traffic low.
            if (refreshAddr >= 0)
            {
                int target = 0x48 + refreshAddr;
                foreach (byte addr in addrs)
                {
                    if (addr - 8 != target) continue;
                    if (_pmicStates.TryGetValue(addr, out PmicState st))
                    {
                        RefreshPmic((byte)target, st);
                        st.Time = now;
                    }
                    break;
                }
            }

            for (int i = 0; i < addrs.Count; i++)
            {
                byte addr = addrs[i];
                if (!_pmicStates.TryGetValue(addr, out PmicState state)) continue;
                if (double.IsNaN(state.Vdd) && double.IsNaN(state.Vin)) continue;
                string group = BuildGroup(addr - 0x50, i);
                if (!double.IsNaN(state.Vdd)) sink.Add(group, "VDD (SWA) Voltage", "V", state.Vdd);
                if (!double.IsNaN(state.Vddq)) sink.Add(group, "VDDQ (SWB) Voltage", "V", state.Vddq);
                if (!double.IsNaN(state.Vpp)) sink.Add(group, "VPP (SWC) Voltage", "V", state.Vpp);
                if (!double.IsNaN(state.Vout18)) sink.Add(group, "1.8V VOUT Voltage", "V", state.Vout18);
                if (!double.IsNaN(state.Vout10)) sink.Add(group, "1.0V VOUT Voltage", "V", state.Vout10);
                if (!double.IsNaN(state.Vin)) sink.Add(group, "VIN Voltage", "V", state.Vin);
                if (!double.IsNaN(state.TotalPower)) sink.Add(group, "Total Power", "W", state.TotalPower);
                if (state.FlagsValid)
                {
                    sink.Add(group, "PMIC High Temperature", "Yes/No", state.HighTemp);
                    sink.Add(group, "PMIC Over Voltage", "Yes/No", state.OverVolt);
                    sink.Add(group, "PMIC Under Voltage", "Yes/No", state.UnderVolt);
                }
            }
        }
        catch
        {
            // never throw out of Read
        }
    }

    private bool PmicPresent(byte addr)
    {
        byte? b1 = _low.SmbusReadByte(addr, 0x3C);
        if (!b1.HasValue) return false;
        byte? b2 = _low.SmbusReadByte(addr, 0x3D);
        if (!b2.HasValue) return false;
        return !(b1.Value == 0xFF && b2.Value == 0xFF);
    }

    private void RefreshPmic(byte addr, PmicState state)
    {
        byte? orig30 = _low.SmbusReadByte(addr, 0x30);
        if (!orig30.HasValue) return;
        byte origR30 = orig30.Value;

        byte? r08 = _low.SmbusReadByte(addr, 0x08);
        byte? r09 = _low.SmbusReadByte(addr, 0x09);
        byte? r0a = _low.SmbusReadByte(addr, 0x0A);
        byte? r0b = _low.SmbusReadByte(addr, 0x0B);
        byte? r33 = _low.SmbusReadByte(addr, 0x33);
        bool okStatus = r08.HasValue && r09.HasValue && r0a.HasValue && r0b.HasValue && r33.HasValue;
        byte v08 = r08 ?? 0, v09 = r09 ?? 0, v0a = r0a ?? 0, v0b = r0b ?? 0, v33 = r33 ?? 0;

        byte? r0c = _low.SmbusReadByte(addr, 0x0C);
        byte? r0d = _low.SmbusReadByte(addr, 0x0D);
        byte? r0e = _low.SmbusReadByte(addr, 0x0E);
        byte? r0f = _low.SmbusReadByte(addr, 0x0F);
        byte? r1a = _low.SmbusReadByte(addr, 0x1A);
        byte? r1b = _low.SmbusReadByte(addr, 0x1B);
        bool okPower = r0c.HasValue && r0d.HasValue && r0e.HasValue && r0f.HasValue && r1a.HasValue && r1b.HasValue;
        byte v0c = r0c ?? 0, v0d = r0d ?? 0, v0e = r0e ?? 0, v1a = r1a ?? 0, v1b = r1b ?? 0;

        double vdd = ReadAdc(addr, origR30, 0, 0.015, 0.2, 2.5);
        double vddq = ReadAdc(addr, origR30, 2, 0.015, 0.2, 2.5);
        double vpp = ReadAdc(addr, origR30, 3, 0.015, 0.2, 2.5);
        double vin = ReadAdc(addr, origR30, 5, 0.070, 3.0, 15.0);
        double v18 = ReadAdc(addr, origR30, 8, 0.015, 0.5, 2.5);
        double v10 = ReadAdc(addr, origR30, 9, 0.015, 0.5, 2.0);
        _low.SmbusWriteByte(addr, 0x30, origR30);

        state.Vdd = vdd;
        state.Vddq = vddq;
        state.Vpp = vpp;
        state.Vin = vin;
        state.Vout18 = v18;
        state.Vout10 = v10;

        if (okPower)
        {
            if ((v1b & 0x40) != 0)
            {
                // Power measurement mode; LSB 125 mW.
                if ((v1a & 0x02) != 0)
                {
                    state.TotalPower = v0c * 0.125;
                }
                else
                {
                    double p = v0c * 0.125;
                    // Per-rail codes are 6-bit fields in R0D/R0E (SWB/SWC).
                    p += (v0d & 0x3F) * 0.125 + (v0e & 0x3F) * 0.125;
                    state.TotalPower = p;
                }
            }
            else
            {
                // Current measurement mode; LSB 125 mA per rail. Convert to power using ADC voltages.
                double p = v0c * 0.125 * (double.IsNaN(vdd) ? 1.1 : vdd);
                if (!double.IsNaN(vddq)) p += (v0d & 0x3F) * 0.125 * vddq;
                if (!double.IsNaN(vpp)) p += (v0e & 0x3F) * 0.125 * vpp;
                state.TotalPower = p;
            }
        }

        if (okStatus)
        {
            state.FlagsValid = true;
            bool highTemp = (v09 & 0x80) != 0 || (v08 & 0x40) != 0;
            bool overVolt = (v08 & 0x01) != 0 || (v0a & 0xB0) != 0;
            bool underVolt = (v08 & 0x2C) != 0 || (v09 & 0x20) != 0 || (v33 & 0x04) != 0 || (v0b & 0x0F) != 0;
            state.HighTemp = highTemp ? 1 : 0;
            state.OverVolt = overVolt ? 1 : 0;
            state.UnderVolt = underVolt ? 1 : 0;
        }
    }

    private double ReadAdc(byte addr, byte origR30, byte select, double lsb, double min, double max)
    {
        byte value = (byte)(0x80 | (select << 3) | (origR30 & 0x07));
        if (!_low.SmbusWriteByte(addr, 0x30, value)) return double.NaN;
        Thread.Sleep(25);
        byte? code = _low.SmbusReadByte(addr, 0x31);
        if (!code.HasValue) return double.NaN;
        Thread.Sleep(5);
        double v = code.Value * lsb;
        if (v < min || v > max) return double.NaN;
        return v;
    }

    private string BuildGroup(int index, int order)
    {
        if (order >= _modules.Count) return $"DDR5 DIMM [#{index}]";
        SmbiosModule m = _modules[order];
        string mfr = NormalizeManufacturer(m.Manufacturer);
        string name = $"{mfr} {m.PartNumber}".Trim();
        string locator = ($"{m.Bank}/{m.Locator}").Trim('/');
        var group = new StringBuilder($"DDR5 DIMM [#{index}]:");
        if (name.Length > 0) group.Append(' ').Append(name);
        if (locator.Length > 0) group.Append(" (").Append(locator).Append(')');
        return group.ToString();
    }

    private static string NormalizeManufacturer(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        string m = value.Trim();
        var key = new StringBuilder();
        foreach (char c in m)
        {
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) key.Append(char.ToLowerInvariant(c));
        }
        string k = key.ToString();
        if (k.Contains("gskill")) return "G.Skill";
        if (k.Contains("corsair")) return "Corsair";
        if (k.Contains("kingston")) return "Kingston";
        if (k.Contains("crucial")) return "Crucial";
        if (k.Contains("samsung")) return "Samsung";
        if (k.Contains("skhynix") || k.Contains("hynix")) return "SK Hynix";
        if (k.Contains("teamgroup")) return "Team Group";
        return m;
    }

    private static string SmbiosGetString(byte[] buf, int start, int end, int index)
    {
        if (index == 0 || start >= end || end > buf.Length) return "";
        int cur = 1;
        int pos = start;
        while (pos < end)
        {
            int z = pos;
            while (z < end && buf[z] != 0) z++;
            if (cur == index) return Encoding.UTF8.GetString(buf, pos, z - pos).Trim();
            cur++;
            pos = z + 1;
        }
        return "";
    }

    private static List<SmbiosModule> SmbiosReadDdr5Modules()
    {
        var list = new List<SmbiosModule>();
        const uint RSMB = 0x5253_4D42;
        uint size = MiscNative.GetSystemFirmwareTable(RSMB, 0, null, 0);
        if (size == 0 || size > 4 * 1024 * 1024) return list;
        byte[] buf = new byte[size];
        uint got = MiscNative.GetSystemFirmwareTable(RSMB, 0, buf, size);
        if (got < 10) return list;
        int end = (int)Math.Min(got, size);
        int off = 8;
        while (off + 4 <= end)
        {
            byte ty = buf[off];
            int len = buf[off + 1];
            if (ty == 127 || len < 4) break;
            int strStart = off + len;
            if (strStart > end) break;
            int strEnd = strStart;
            while (strEnd + 1 < end && !(buf[strEnd] == 0 && buf[strEnd + 1] == 0)) strEnd++;
            if (ty == 17 && len >= 0x1B && buf[off + 0x12] == 0x22)
            {
                string locator = SmbiosGetString(buf, strStart, strEnd, buf[off + 0x10]);
                string bank = SmbiosGetString(buf, strStart, strEnd, buf[off + 0x11]);
                string manufacturer = SmbiosGetString(buf, strStart, strEnd, buf[off + 0x17]);
                string partNumber = SmbiosGetString(buf, strStart, strEnd, buf[off + 0x1A]);
                if (partNumber.Length > 0 || locator.Length > 0)
                {
                    list.Add(new SmbiosModule { Bank = bank, Locator = locator, Manufacturer = manufacturer, PartNumber = partNumber });
                }
            }
            if (strEnd + 2 <= off) break;
            off = strEnd + 2;
        }
        list.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.Bank, b.Bank);
            return c != 0 ? c : string.CompareOrdinal(a.Locator, b.Locator);
        });
        return list;
    }
}
