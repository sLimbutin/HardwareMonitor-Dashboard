// Port of bridge/storage.rs: drive activity, capacity, volumes and NVMe / SATA S.M.A.R.T. data.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareMonitor.Bridge;

public sealed class StorageSensors
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 1;
    private const uint FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
    private const uint IOCTL_DISK_PERFORMANCE = 0x70020;
    private const uint IOCTL_DISK_GET_LENGTH_INFO = 0x7405C;
    private const uint IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x2D1080;
    private const uint IOCTL_STORAGE_PREDICT_FAILURE = 0x2D1100;
    private const uint IOCTL_SCSI_PASS_THROUGH_DIRECT = 0x4D014;
    private const uint STORAGE_DEVICE_PROPERTY = 0;
    private const uint STORAGE_DEVICE_PROTOCOL_SPECIFIC_PROPERTY = 49;
    private const int BUS_TYPE_USB = 7;
    private const int BUS_TYPE_RAID = 8;
    private const int BUS_TYPE_SATA = 11;
    private const int BUS_TYPE_NVME = 17;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, uint inLen, IntPtr outBuf, uint outLen, out uint ret, IntPtr ov);

    [DllImport("kernel32.dll")]
    private static extern int CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetLogicalDriveStringsW(uint len, [Out] char[] buf);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetDriveTypeW(string root);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetDiskFreeSpaceExW(string path, out ulong freeAvail, out ulong total, out ulong totalFree);

    // ── Byte helpers ─────────────────────────────────────────────────────────

    private static ushort U16At(byte[] b, int o) => o + 2 > b.Length ? (ushort)0 : BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o, 2));
    private static uint U32At(byte[] b, int o) => o + 4 > b.Length ? 0u : BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o, 4));
    private static int I32At(byte[] b, int o) => unchecked((int)U32At(b, o));
    private static long I64At(byte[] b, int o) => o + 8 > b.Length ? 0L : BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(o, 8));
    private static ulong U64At(byte[] b, int o) => unchecked((ulong)I64At(b, o));

    private static void PutU16(byte[] b, int o, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o, 2), v);
    private static void PutU32(byte[] b, int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o, 4), v);

    // ── Handles / IOCTL ──────────────────────────────────────────────────────

    private sealed class Handle : IDisposable
    {
        public IntPtr H;
        public Handle(IntPtr h) { H = h; }
        public void Dispose()
        {
            if (H != new IntPtr(-1) && H != IntPtr.Zero) CloseHandle(H);
            H = IntPtr.Zero;
        }
    }

    private static Handle OpenPath(string path, uint access)
    {
        IntPtr h = CreateFileW(path, access, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == new IntPtr(-1) || h == IntPtr.Zero) return null;
        return new Handle(h);
    }

    private static Handle OpenDrive(uint n, uint access) => OpenPath("\\\\.\\PhysicalDrive" + n, access);

    private static unsafe (bool ok, uint ret) Ioctl(Handle h, uint code, byte[] inBuf, byte[] outBuf)
    {
        uint ret = 0;
        fixed (byte* ip = inBuf)
        fixed (byte* op = outBuf)
        {
            IntPtr inp = inBuf == null ? IntPtr.Zero : (IntPtr)ip;
            uint il = inBuf == null ? 0u : (uint)inBuf.Length;
            IntPtr outp = outBuf == null ? IntPtr.Zero : (IntPtr)op;
            uint ol = outBuf == null ? 0u : (uint)outBuf.Length;
            int ok = DeviceIoControl(h.H, code, inp, il, outp, ol, out ret, IntPtr.Zero);
            return (ok != 0, ret);
        }
    }

    // ── State ────────────────────────────────────────────────────────────────

    private sealed class PerfState
    {
        public long BytesRead;
        public long BytesWritten;
        public long ReadTime;
        public long WriteTime;
        public long IdleTime;
        public long QueryTime;
        public double Time;
    }

    private sealed class PerfSnapshot
    {
        public long BytesRead;
        public long BytesWritten;
        public double ReadActivity;
        public double WriteActivity;
        public double TotalActivity;
        public double ReadRateMb;
        public double WriteRateMb;
    }

    private sealed class DriveInfo
    {
        public uint Number;
        public string Model = "";
        public string Serial = "";
        public string DescriptorModel = "";
        public string DescriptorSerial = "";
        public int BusType;
        public bool IsNvme;
        public byte[] NvmeSmart;
        public byte[] AtaSmart;
        public bool HasPredict;
        public bool PredictFailure;
        public double CapacityBytes;
    }

    private sealed class VolumeInfo
    {
        public uint Disk;
        public string Letter = "";
        public double TotalGb;
        public double FreeGb;
        public double UsedGb;
    }

    private readonly Dictionary<uint, PerfState> _perfPrev = new();
    private volatile List<DriveInfo> _drives = new();
    private volatile Dictionary<uint, List<VolumeInfo>> _volumes = new();
    private double _lastScan = -100.0;
    private double _lastVolumeScan = -100.0;
    private readonly Stopwatch _t0 = Stopwatch.StartNew();

    public StorageSensors() { }

    private double Now() => _t0.Elapsed.TotalSeconds;

    // Slow catalog refresh: discovers drives, volumes and S.M.A.R.T. data. Runs on the slow refresh thread.
    public void Scan()
    {
        try
        {
            double now = Now();
            if (now - _lastScan >= 10.0 || _drives.Count == 0)
            {
                _lastScan = now;
                _drives = DiscoverDrives();
            }
            if (now - _lastVolumeScan >= 10.0 || _volumes.Count == 0)
            {
                _lastVolumeScan = now;
                _volumes = EnumerateVolumes();
            }
        }
        catch
        {
            // never throw out of Scan
        }
    }

    public void Read(Sink sink)
    {
        try
        {
            double now = Now();
            List<DriveInfo> drives = _drives;
            Dictionary<uint, List<VolumeInfo>> volumes = _volumes;
            foreach (DriveInfo d in drives)
            {
                if (string.IsNullOrEmpty(d.Model)) continue;
                volumes.TryGetValue(d.Number, out List<VolumeInfo> vols);
                string letter = "";
                if (d.BusType != BUS_TYPE_RAID && vols != null && vols.Count > 0) letter = vols[0].Letter;

                string primary = d.Model + (d.Serial.Length > 0 ? $" ({d.Serial})" : "");
                var driveNames = new List<string> { primary };
                if (d.DescriptorModel.Length > 0)
                {
                    string desc = d.DescriptorModel + (d.DescriptorSerial.Length > 0 ? $" ({d.DescriptorSerial})" : "");
                    if (desc != primary) driveNames.Add(desc);
                }
                PerfSnapshot perf = ReadPerformance(d, now);
                foreach (string nm in driveNames) EmitDrive(d, nm, vols, perf, sink);
                if (letter.Length > 0) EmitDrive(d, $"{primary} [{letter}]", vols, perf, sink);

                string smartBase = $"S.M.A.R.T.: {primary}";
                if (d.IsNvme && d.NvmeSmart != null)
                {
                    ReadNvmeSmart(d, smartBase, sink);
                    if (letter.Length > 0) ReadNvmeSmart(d, $"{smartBase} [{letter}]", sink);
                }
                else if (d.AtaSmart != null || d.HasPredict)
                {
                    ReadAtaSmart(d, smartBase, sink);
                    if (letter.Length > 0) ReadAtaSmart(d, $"{smartBase} [{letter}]", sink);
                }
            }
        }
        catch
        {
            // never throw out of Read
        }
    }

    private PerfSnapshot ReadPerformance(DriveInfo d, double now)
    {
        using Handle h = OpenDrive(d.Number, GENERIC_READ);
        if (h == null) return null;
        byte[] buf = new byte[88];
        var (ok, ret) = Ioctl(h, IOCTL_DISK_PERFORMANCE, null, buf);
        if (!ok || ret < 64) return null;
        var cur = new PerfState
        {
            BytesRead = I64At(buf, 0),
            BytesWritten = I64At(buf, 8),
            ReadTime = I64At(buf, 16),
            WriteTime = I64At(buf, 24),
            IdleTime = I64At(buf, 32),
            QueryTime = I64At(buf, 56),
            Time = now,
        };
        var snap = new PerfSnapshot { BytesRead = cur.BytesRead, BytesWritten = cur.BytesWritten };
        if (_perfPrev.TryGetValue(d.Number, out PerfState prev))
        {
            long dq = unchecked(cur.QueryTime - prev.QueryTime);
            long dr = unchecked(cur.BytesRead - prev.BytesRead);
            long dw = unchecked(cur.BytesWritten - prev.BytesWritten);
            long dReadTime = unchecked(cur.ReadTime - prev.ReadTime);
            long dWriteTime = unchecked(cur.WriteTime - prev.WriteTime);
            long dIdle = unchecked(cur.IdleTime - prev.IdleTime);
            double dt = now - prev.Time;
            if (dq > 0)
            {
                snap.ReadActivity = Clamp100((double)dReadTime * 100.0 / dq);
                snap.WriteActivity = Clamp100((double)dWriteTime * 100.0 / dq);
                snap.TotalActivity = Clamp100((double)unchecked(dq - dIdle) * 100.0 / dq);
            }
            if (dt > 0.05)
            {
                snap.ReadRateMb = (double)Math.Max(dr, 0) / dt / 1e6;
                snap.WriteRateMb = (double)Math.Max(dw, 0) / dt / 1e6;
            }
        }
        _perfPrev[d.Number] = cur;
        return snap;
    }

    private static double Clamp100(double v) => v < 0.0 ? 0.0 : v > 100.0 ? 100.0 : v;

    private static void EmitDrive(DriveInfo d, string driveName, List<VolumeInfo> vols, PerfSnapshot perf, Sink sink)
    {
        string group = "Drive: " + driveName;
        if (perf != null)
        {
            sink.Add(group, "Read Activity", "%", perf.ReadActivity);
            sink.Add(group, "Write Activity", "%", perf.WriteActivity);
            sink.Add(group, "Total Activity", "%", perf.TotalActivity);
            sink.Add(group, "Read Rate", "MB/s", perf.ReadRateMb);
            sink.Add(group, "Write Rate", "MB/s", perf.WriteRateMb);
            sink.Add(group, "Read Total", "MB", (double)perf.BytesRead / 1e6);
            sink.Add(group, "Write Total", "MB", (double)perf.BytesWritten / 1e6);
        }
        if (d.CapacityBytes > 0.0) sink.Add(group, "Capacity", "GB", d.CapacityBytes / 1e9);
        if (vols != null && vols.Count > 0) EmitVolumes(driveName, vols, sink);
    }

    private static void EmitVolumes(string driveName, List<VolumeInfo> vols, Sink sink)
    {
        string group = "Drive: " + driveName;
        foreach (VolumeInfo v in vols)
        {
            string suffix = vols.Count > 1 ? $" ({v.Letter.TrimEnd(':')})" : "";
            if (v.TotalGb > 0.0)
            {
                sink.Add(group, $"Total Space{suffix}", "GB", v.TotalGb);
                sink.Add(group, $"Used Space{suffix}", "GB", v.UsedGb);
                sink.Add(group, $"Free Space{suffix}", "GB", v.FreeGb);
                sink.Add(group, $"Used Space{suffix}", "%", v.UsedGb * 100.0 / v.TotalGb);
                sink.Add(group, $"Free Space{suffix}", "%", v.FreeGb * 100.0 / v.TotalGb);
            }
        }
    }

    private static List<DriveInfo> DiscoverDrives()
    {
        var list = new List<DriveInfo>();
        for (uint n = 0; n < 32; n++)
        {
            DriveInfo d = Identify(n);
            if (d == null) continue;
            if (string.IsNullOrEmpty(d.Model) || d.Model.ToUpperInvariant().Contains("STORAGE DEVICE")) continue;
            d.CapacityBytes = GetLength(n);
            RefreshSmart(d);
            list.Add(d);
        }
        return list;
    }

    private static double GetLength(uint n)
    {
        using Handle h = OpenDrive(n, GENERIC_READ);
        if (h == null) return 0.0;
        byte[] buf = new byte[8];
        var (ok, ret) = Ioctl(h, IOCTL_DISK_GET_LENGTH_INFO, null, buf);
        if (ok && ret >= 8)
        {
            long len = I64At(buf, 0);
            if (len > 0) return (double)len;
        }
        return 0.0;
    }

    private static DriveInfo Identify(uint n)
    {
        using Handle h = OpenDrive(n, 0);
        if (h == null) return null;
        byte[] inBuf = new byte[12];
        PutU32(inBuf, 0, STORAGE_DEVICE_PROPERTY);
        PutU32(inBuf, 4, 0);
        byte[] outBuf = new byte[1024];
        var (ok, ret) = Ioctl(h, IOCTL_STORAGE_QUERY_PROPERTY, inBuf, outBuf);
        if (!ok || ret < 36) return null;
        int busType = I32At(outBuf, 28);
        string vendor = AsciiZ(outBuf, I32At(outBuf, 12));
        string product = AsciiZ(outBuf, I32At(outBuf, 16));
        string serial = AsciiZ(outBuf, I32At(outBuf, 24));
        var d = new DriveInfo
        {
            Number = n,
            BusType = busType,
            Model = product.Trim(),
            Serial = serial.Trim(),
        };
        if (busType == BUS_TYPE_NVME)
        {
            d.IsNvme = true;
            byte[] id = ProtocolQuery(h, 1, 1, 4096);
            if (id != null && id.Length >= 64)
            {
                string model = AsciiRange(id, 24, 40).Trim();
                string nvSerial = AsciiRange(id, 4, 20).Trim();
                if (model.Length > 0) d.Model = model;
                if (nvSerial.Length > 0) d.Serial = nvSerial;
            }
        }
        else if (busType == BUS_TYPE_USB || busType == BUS_TYPE_SATA)
        {
            (string am, string aser, bool okAta) = AtaIdentifyByNumber(n);
            if (vendor.Length > 0 && d.Model.Length > 0 && !product.ToUpperInvariant().Contains(vendor.ToUpperInvariant()))
                d.Model = vendor + " " + d.Model;
            else if (vendor.Length > 0 && d.Model.Length == 0)
                d.Model = vendor;
            if (okAta)
            {
                d.DescriptorModel = d.Model;
                d.DescriptorSerial = d.Serial;
                if (am.Length > 0) d.Model = am;
                if (aser.Length > 0) d.Serial = aser;
            }
        }
        else if (vendor.Length > 0 && d.Model.Length > 0 && !product.ToUpperInvariant().Contains(vendor.ToUpperInvariant()))
        {
            d.Model = vendor + " " + d.Model;
        }
        else if (vendor.Length > 0 && d.Model.Length == 0)
        {
            d.Model = vendor;
        }
        return d;
    }

    private static string AsciiRange(byte[] bytes, int offset, int count)
    {
        var sb = new StringBuilder(count);
        for (int i = 0; i < count; i++) sb.Append((char)bytes[offset + i]);
        return sb.ToString();
    }

    private static string AsciiZ(byte[] buf, int offset)
    {
        if (offset <= 0 || offset >= buf.Length) return "";
        int end = offset;
        while (end < buf.Length && buf[end] != 0) end++;
        return AsciiRange(buf, offset, end - offset).Trim('\0', ' ', '\r', '\n');
    }

    private static byte[] ProtocolQuery(Handle h, uint dataType, uint requestValue, int dataLength)
    {
        byte[] q = new byte[48];
        PutU32(q, 0, STORAGE_DEVICE_PROTOCOL_SPECIFIC_PROPERTY);
        PutU32(q, 4, 0);
        PutU32(q, 8, 3); // ProtocolType = NVMe
        PutU32(q, 12, dataType);
        PutU32(q, 16, requestValue);
        PutU32(q, 24, 40); // ProtocolDataOffset
        PutU32(q, 28, (uint)dataLength);
        byte[] outBuf = new byte[48 + dataLength];
        var (ok, _) = Ioctl(h, IOCTL_STORAGE_QUERY_PROPERTY, q, outBuf);
        if (!ok) return null;
        int dataOff = 8 + I32At(outBuf, 24);
        if (dataOff < 0 || dataOff + dataLength > outBuf.Length) return null;
        byte[] result = new byte[dataLength];
        Array.Copy(outBuf, dataOff, result, 0, dataLength);
        return result;
    }

    private static byte[] AtaPassThrough16(Handle h, byte command, byte features, byte lbaLow, byte lbaMid, byte lbaHigh)
    {
        byte[] dataBuf = new byte[512];
        byte[] buf = new byte[56 + 64];
        PutU16(buf, 0, 56);
        buf[6] = 16; // CdbLength
        buf[8] = 1;  // DataIn
        PutU32(buf, 12, 512);
        PutU32(buf, 16, 5);
        buf[36] = 0x85; // ATA PASS-THROUGH (16)
        buf[37] = 4 << 1; // PIO data-in
        buf[38] = 0x0E; // T_DIR=1, BYTE_BLOCK=1, T_LENGTH=2
        buf[40] = features;
        buf[42] = 1; // SECTOR_COUNT
        buf[44] = lbaLow;
        buf[46] = lbaMid;
        buf[48] = lbaHigh;
        buf[50] = command;
        uint ret;
        unsafe
        {
            fixed (byte* bp = buf)
            fixed (byte* dp = dataBuf)
            {
                *(ulong*)(bp + 24) = (ulong)dp;
                int ok = DeviceIoControl(h.H, IOCTL_SCSI_PASS_THROUGH_DIRECT, (IntPtr)bp, 56, (IntPtr)bp, (uint)(56 + 64), out ret, IntPtr.Zero);
                if (ok == 0 || buf[2] != 0) return null;
            }
        }
        return dataBuf;
    }

    private static string AtaString(byte[] data, int offset, int length)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i + 1 < length)
        {
            if (offset + i + 1 < data.Length)
            {
                sb.Append((char)data[offset + i + 1]);
                sb.Append((char)data[offset + i]);
            }
            i += 2;
        }
        return sb.ToString().Replace('\0', ' ').Trim();
    }

    private static (string Model, string Serial, bool Ok) AtaIdentifyByNumber(uint n)
    {
        using Handle h = OpenDrive(n, GENERIC_READ);
        if (h == null) return ("", "", false);
        byte[] data = AtaPassThrough16(h, 0xEC, 0, 0, 0, 0);
        if (data == null) return ("", "", false);
        string model = AtaString(data, 54, 40);
        string serial = AtaString(data, 20, 20);
        if (model.Trim().Length == 0 && serial.Trim().Length == 0) return ("", "", false);
        return (model.Trim(), serial.Trim(), true);
    }

    private static void RefreshSmart(DriveInfo d)
    {
        if (d.IsNvme)
        {
            using Handle h = OpenDrive(d.Number, 0);
            if (h != null) d.NvmeSmart = ProtocolQuery(h, 2, 2, 512);
            return;
        }
        if (d.BusType != BUS_TYPE_USB && d.BusType != BUS_TYPE_SATA) return;
        using Handle hd = OpenDrive(d.Number, GENERIC_READ);
        if (hd == null) return;
        byte[] smart = AtaPassThrough16(hd, 0xB0, 0xD0, 0, 0x4F, 0xC2);
        if (smart != null)
        {
            bool any = false;
            for (int i = 2; i < smart.Length && i < 2 + 360; i++) { if (smart[i] != 0) { any = true; break; } }
            if (any) d.AtaSmart = smart;
        }
        byte[] pred = new byte[4 + 512];
        var (ok, ret) = Ioctl(hd, IOCTL_STORAGE_PREDICT_FAILURE, null, pred);
        if (ok)
        {
            d.HasPredict = true;
            d.PredictFailure = ret >= 4 && U32At(pred, 0) != 0;
        }
    }

    private static Dictionary<uint, List<VolumeInfo>> EnumerateVolumes()
    {
        var map = new Dictionary<uint, List<VolumeInfo>>();
        char[] buf = new char[512];
        int n = (int)GetLogicalDriveStringsW((uint)buf.Length, buf);
        int pos = 0;
        while (pos < n)
        {
            int end = pos;
            while (end < n && buf[end] != '\0') end++;
            if (end == pos) break;
            string root = new string(buf, pos, end - pos);
            pos = end + 1;
            if (root.Length < 2 || root[1] != ':') continue;
            uint dtype = GetDriveTypeW(root);
            if (dtype != 2 && dtype != 3 && dtype != 6) continue;
            ulong freeAvail, totalBytes, totalFree;
            int ok = GetDiskFreeSpaceExW(root, out freeAvail, out totalBytes, out totalFree);
            if (ok == 0 || totalBytes == 0) continue;
            string letter = root.Substring(0, 2);
            using Handle h = OpenPath("\\\\.\\" + letter, 0);
            if (h == null) continue;
            byte[] outBuf = new byte[12];
            var (ok2, ret) = Ioctl(h, IOCTL_STORAGE_GET_DEVICE_NUMBER, null, outBuf);
            if (!ok2 || ret < 12) continue;
            uint disk = unchecked((uint)I32At(outBuf, 4));
            var vi = new VolumeInfo
            {
                Disk = disk,
                Letter = letter,
                TotalGb = (double)totalBytes / 1e9,
                FreeGb = (double)totalFree / 1e9,
                UsedGb = (double)(totalBytes > totalFree ? totalBytes - totalFree : 0) / 1e9,
            };
            if (!map.TryGetValue(disk, out List<VolumeInfo> list)) { list = new List<VolumeInfo>(); map[disk] = list; }
            list.Add(vi);
        }
        foreach (List<VolumeInfo> list in map.Values) list.Sort((a, b) => string.CompareOrdinal(a.Letter, b.Letter));
        return map;
    }

    private static double Round1(double v) => Math.Round(v * 10.0, MidpointRounding.AwayFromZero) / 10.0;

    private static double U128ToDouble(byte[] data, int offset)
    {
        ulong low = U64At(data, offset);
        ulong high = U64At(data, offset + 8);
        if (high > 1_000_000UL) return -1.0;
        return (double)low + (double)high * 18446744073709551616.0;
    }

    private static void AddU128(string group, string label, string unit, byte[] data, int offset, Sink sink)
    {
        if (offset + 16 > data.Length) return;
        double v = U128ToDouble(data, offset);
        if (v >= 0.0 && v < 1e15) sink.Add(group, label, unit, v);
    }

    private static void ReadNvmeSmart(DriveInfo d, string group, Sink sink)
    {
        byte[] s = d.NvmeSmart;
        if (s == null || s.Length < 200) return;
        double tempK = U16At(s, 1);
        double tempC = tempK - 273.15;
        if (tempC > -50.0 && tempC < 150.0) sink.Add(group, "Drive Temperature", "°C", Round1(tempC));
        for (int i = 0; i < 2; i++)
        {
            int o = 200 + i * 2;
            if (o + 1 >= s.Length) break;
            double k = U16At(s, o);
            if (k == 0) continue;
            double tc = k - 273.15;
            if (tc > -50.0 && tc < 150.0)
                sink.Add(group, i == 0 ? "Drive Temperature 2" : "Drive Temperature 3", "°C", Round1(tc));
        }
        int criticalWarning = s[0];
        int spare = s[3];
        int spareThreshold = s[4];
        int used = s[5];
        sink.Add(group, "Drive Remaining Life", "%", Math.Max(0.0, 100.0 - used));
        sink.Add(group, "Drive Available Spare", "%", spare);
        sink.Add(group, "Drive Available Spare Threshold", "%", spareThreshold);
        sink.Add(group, "Drive Percentage Used", "%", used);
        sink.Add(group, "Drive Failure", "Yes/No", (criticalWarning & 0x04) != 0 ? 1.0 : 0.0);
        sink.Add(group, "Drive Warning", "Yes/No", (criticalWarning & 0x03) != 0 ? 1.0 : 0.0);
        sink.Add(group, "Drive Critical Warning", "", criticalWarning);
        double readsGb = U128ToDouble(s, 32) * 512000.0 / 1e9;
        double writesGb = U128ToDouble(s, 48) * 512000.0 / 1e9;
        if (readsGb >= 0.0 && readsGb < 1e9) sink.Add(group, "Total Host Reads", "GB", readsGb);
        if (writesGb >= 0.0 && writesGb < 1e9) sink.Add(group, "Total Host Writes", "GB", writesGb);
        AddU128(group, "Drive Host Read Commands", "", s, 64, sink);
        AddU128(group, "Drive Host Write Commands", "", s, 80, sink);
        AddU128(group, "Drive Controller Busy Time", "min", s, 96, sink);
        AddU128(group, "Drive Power On Cycles", "", s, 112, sink);
        AddU128(group, "Drive Power On Hours", "h", s, 128, sink);
        AddU128(group, "Drive Unsafe Shutdowns", "", s, 144, sink);
        AddU128(group, "Drive Media Errors", "", s, 160, sink);
        AddU128(group, "Drive Error Log Entries", "", s, 176, sink);
        if (s.Length >= 200)
        {
            sink.Add(group, "Drive Warning Temperature Time", "min", U32At(s, 192));
            sink.Add(group, "Drive Critical Temperature Time", "min", U32At(s, 196));
        }
    }

    private static string AtaAttributeName(byte id)
    {
        return id switch
        {
            0x01 => "Raw Read Error Rate",
            0x02 => "Throughput Performance",
            0x03 => "Spin-Up Time",
            0x04 => "Start/Stop Count",
            0x05 => "Reallocated Sectors Count",
            0x06 => "Read Channel Margin",
            0x07 => "Seek Error Rate",
            0x08 => "Seek Time Performance",
            0x09 => "Power-On Hours",
            0x0A => "Spin Retry Count",
            0x0B => "Recalibration Retries",
            0x0C => "Power Cycle Count",
            0x0D => "Soft Read Error Rate",
            0xB7 => "SATA Downshift Error Count",
            0xB8 => "End-to-End Error",
            0xBB => "Reported Uncorrectable Errors",
            0xBC => "Command Timeout",
            0xBD => "High Fly Writes",
            0xBE => "Airflow Temperature",
            0xBF => "G-Sense Error Rate",
            0xC0 => "Power-Off Retract Count",
            0xC1 => "Load/Unload Cycle Count",
            0xC2 => "Temperature",
            0xC3 => "Hardware ECC Recovered",
            0xC4 => "Reallocation Event Count",
            0xC5 => "Current Pending Sector Count",
            0xC6 => "Uncorrectable Sector Count",
            0xC7 => "UltraDMA CRC Error Count",
            0xC8 => "Write Error Rate",
            0xCA => "Data Address Mark Errors",
            0xE7 => "Remaining Life",
            0xE8 => "Available Spare",
            0xE9 => "Media Wearout Indicator",
            0xF1 => "Total LBAs Written",
            0xF2 => "Total LBAs Read",
            0xF4 => "Total Host Writes",
            0xF5 => "Total Host Reads",
            _ => $"Attribute 0x{id:X2}",
        };
    }

    private static void ReadAtaSmart(DriveInfo d, string group, Sink sink)
    {
        bool haveTemp = false;
        double temp = double.NaN;
        double remainingLife = double.NaN;
        double spare = double.NaN;
        double hours = double.NaN;
        double cycles = double.NaN;
        byte[] s = d.AtaSmart;
        if (s != null && s.Length >= 512)
        {
            for (int i = 0; i < 30; i++)
            {
                int o = 2 + i * 12;
                if (o + 12 > s.Length) break;
                byte id = s[o];
                if (id == 0) continue;
                double norm = s[o + 3];
                ulong rawAcc = 0;
                for (int b = 0; b < 6; b++) rawAcc |= (ulong)s[o + 5 + b] << (8 * b);
                double raw = (double)rawAcc;
                if (id == 0xBE || id == 0xC2)
                {
                    byte t = s[o + 5] != 0 ? s[o + 5] : s[o + 6];
                    raw = t;
                    if (id == 0xC2 || !haveTemp) { temp = t; haveTemp = true; }
                }
                if (id == 0x09 && raw == 0.0 && s[o + 5] == 0 && s[o + 6] != 0) raw = s[o + 6];
                if (id == 0x09) hours = raw;
                if (id == 0x0C) cycles = raw;
                if (id == 0xE7 || id == 0xE9 || id == 0xCA) remainingLife = norm;
                if (id == 0xE8) spare = norm;
                string unit = (id == 0xBE || id == 0xC2) ? "°C" : id == 0x09 ? "h" : "";
                string name = AtaAttributeName(id);
                sink.Add(group, $"S.M.A.R.T. {name}", unit, raw);
            }
        }
        if (haveTemp) sink.Add(group, "Drive Temperature", "°C", temp);
        if (hours >= 0.0) sink.Add(group, "Power On Hours", "h", hours);
        if (cycles >= 0.0) sink.Add(group, "Power On Cycles", "", cycles);
        if (remainingLife >= 0.0) sink.Add(group, "Drive Remaining Life", "%", remainingLife);
        if (spare >= 0.0) sink.Add(group, "Drive Available Spare", "%", spare);
        if (d.HasPredict)
        {
            sink.Add(group, "Drive Failure", "Yes/No", d.PredictFailure ? 1.0 : 0.0);
            sink.Add(group, "Drive Warning", "Yes/No", 0.0);
        }
    }
}
