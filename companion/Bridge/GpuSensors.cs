// Port of bridge/gpu.rs: GPU sensors from ADL PMLog, DXGI and PDH performance counters.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareMonitor.Bridge;

public sealed unsafe class GpuSensors
{
    private const int ADL_MAX_PATH = 256;
    private const int ADL_PMLOG_MAX_SENSORS = 256;
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;

    // ── Native imports ───────────────────────────────────────────────────────

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr LoadLibraryW(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true, BestFitMapping = false)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetProcessHeap();

    [DllImport("kernel32.dll")]
    private static extern IntPtr HeapAlloc(IntPtr heap, uint flags, nuint bytes);

    [DllImport("kernel32.dll")]
    private static extern int HeapFree(IntPtr heap, uint flags, IntPtr mem);

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhOpenQueryW(string dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(IntPtr query);

    // ── ADL structures ───────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterInfo
    {
        public int Size;
        public int AdapterIndex;
        public fixed byte Udid[ADL_MAX_PATH];
        public int BusNumber;
        public int DeviceNumber;
        public int FunctionNumber;
        public int VendorId;
        public fixed byte AdapterName[ADL_MAX_PATH];
        public fixed byte DisplayName[ADL_MAX_PATH];
        public int Present;
        public int Exist;
        public fixed byte DriverPath[ADL_MAX_PATH];
        public fixed byte DriverPathExt[ADL_MAX_PATH];
        public fixed byte PnpString[ADL_MAX_PATH];
        public int OsDisplayIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SingleSensor
    {
        public int Supported;
        public int Value;
    }

    private unsafe struct AdlApi
    {
        public IntPtr Module;
        public delegate* unmanaged[Cdecl]<IntPtr, int> MainControlDestroy;
        public delegate* unmanaged[Cdecl]<IntPtr, int*, int> AdapterCountGet;
        public delegate* unmanaged[Cdecl]<IntPtr, void*, int, int> AdapterInfoGet;
        public delegate* unmanaged[Cdecl]<IntPtr, int, int*, int> AdapterActiveGet;
        public delegate* unmanaged[Cdecl]<IntPtr, int, PmLogBlock*, int> QueryPmLogGet;
        public delegate* unmanaged[Cdecl]<IntPtr, int, void*, int> MemoryInfoX4Get;
        public delegate* unmanaged[Cdecl]<IntPtr, int, int*, int> DedicatedVramUsageGet;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PmLogBlock
    {
        public int Size;
        public SingleSensor Sensors0;
        // 256 SingleSensor entries follow; access through pointer arithmetic.
    }

    // ── DXGI structures ──────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct Guid
    {
        public uint Data1;
        public ushort Data2;
        public ushort Data3;
        public byte B0, B1, B2, B3, B4, B5, B6, B7;

        public Guid(uint d1, ushort d2, ushort d3, byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7)
        {
            Data1 = d1; Data2 = d2; Data3 = d3;
            B0 = b0; B1 = b1; B2 = b2; B3 = b3; B4 = b4; B5 = b5; B6 = b6; B7 = b7;
        }
    }

    private static Guid IidIdxgiFactory1 => new Guid(0x770aae78, 0xf26f, 0x4dba, 0xa8, 0x29, 0x25, 0x3c, 0x83, 0xd1, 0xb3, 0x87);
    private static Guid IidIdxgiAdapter3 => new Guid(0x645967a4, 0x1392, 0x4310, 0xa7, 0x98, 0x80, 0x53, 0xce, 0x3e, 0x93, 0xfd);

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiAdapterDesc1
    {
        public fixed ushort Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public Luid AdapterLuid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiQueryVideoMemoryInfo
    {
        public ulong Budget;
        public ulong CurrentUsage;
        public ulong AvailableForReservation;
        public ulong CurrentReservation;
    }

    // ── PDH structures ───────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhItem
    {
        public ushort* Name;
        public uint Status;
        public double Value;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static byte[] Wide(string s) => Encoding.Unicode.GetBytes(s + "\0");

    private static string AnsiFixed(byte* buf, int len)
    {
        int end = 0;
        while (end < len && buf[end] != 0) end++;
        return Encoding.UTF8.GetString(buf, end).Trim();
    }

    private static string Utf16Fixed(ushort* buf, int len)
    {
        int end = 0;
        while (end < len && buf[end] != 0) end++;
        return new string((char*)buf, 0, end).Trim();
    }

    private static string PwstrToString(ushort* p)
    {
        if (p == null) return "";
        int len = 0;
        while (len < 1024 && p[len] != 0) len++;
        return new string((char*)p, 0, len);
    }

    private static IntPtr HeapAllocBytes(nuint bytes)
    {
        IntPtr heap = GetProcessHeap();
        if (heap == IntPtr.Zero) return IntPtr.Zero;
        return HeapAlloc(heap, 0, Math.Max((nuint)1, bytes));
    }

    private static void HeapFreePtr(IntPtr p)
    {
        if (p == IntPtr.Zero) return;
        IntPtr heap = GetProcessHeap();
        if (heap != IntPtr.Zero) HeapFree(heap, 0, p);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr AdlAlloc(int size)
    {
        IntPtr heap = GetProcessHeap();
        if (heap == IntPtr.Zero) return IntPtr.Zero;
        nuint bytes = size > 0 ? (nuint)size : (nuint)1;
        return HeapAlloc(heap, 0, bytes);
    }

    private static IntPtr VtblFn(IntPtr obj, int slot)
    {
        IntPtr vtbl = *(IntPtr*)obj;
        return *(IntPtr*)(vtbl + slot * IntPtr.Size);
    }

    private static void ComRelease(IntPtr obj)
    {
        if (obj == IntPtr.Zero) return;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)VtblFn(obj, 2);
        release(obj);
    }

    private static int FindCi(string hay, string needle)
    {
        return hay.ToLowerInvariant().IndexOf(needle.ToLowerInvariant(), StringComparison.Ordinal);
    }

    private static string TitleCase(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool start = true;
        foreach (char ch in s)
        {
            if (ch == ' ') { sb.Append(' '); start = true; continue; }
            if (start && char.IsLetter(ch))
            {
                sb.Append(char.ToUpperInvariant(ch));
                start = false;
            }
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string EngineLabel(string eng)
    {
        string t = eng.Trim().ToLowerInvariant();
        if (t.Length == 0) return null;
        return t switch
        {
            "3d" => "D3D 3D",
            "high priority 3d" => "D3D High Priority 3D",
            "copy" => "D3D Copy",
            "high priority copy" => "D3D High Priority Copy",
            "high priority compute" => "D3D High Priority Compute",
            _ => "D3D " + TitleCase(t),
        };
    }

    private static string HwinfoEngineLabel(string eng)
    {
        string t = eng.Trim().ToLowerInvariant();
        return t switch
        {
            "video decode 0" => "GPU Video Decode 0 Usage",
            "video decode 1" => "GPU Video Decode 1 Usage",
            "video encode 0" => "GPU Video Encode 0 Usage",
            "compute 0" => "GPU Computing (Compute 0) Usage",
            "compute 1" => "GPU Computing (Compute 1) Usage",
            "compute 3" => "GPU Computing (Compute 3) Usage",
            "high priority compute" => "GPU Computing (High Priority Compute) Usage",
            _ => null,
        };
    }

    private static string EngineMatchesAdapter(string instance, bool hasLuid, uint luidHigh, uint luidLow)
    {
        if (!hasLuid || string.IsNullOrEmpty(instance)) return null;
        int li = FindCi(instance, "_luid_");
        if (li < 0 || li + 6 > instance.Length) return null;
        string rest = instance.Substring(li + 6);
        string[] parts = rest.Split('_');
        if (parts.Length < 7) return null;
        string hs = parts[0].StartsWith("0x", StringComparison.Ordinal) ? parts[0].Substring(2)
            : parts[0].StartsWith("0X", StringComparison.Ordinal) ? parts[0].Substring(2) : parts[0];
        string ls = parts[1].StartsWith("0x", StringComparison.Ordinal) ? parts[1].Substring(2)
            : parts[1].StartsWith("0X", StringComparison.Ordinal) ? parts[1].Substring(2) : parts[1];
        if (!uint.TryParse(hs, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint hi)) return null;
        if (!uint.TryParse(ls, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint lo)) return null;
        if (hi != luidHigh || lo != luidLow) return null;
        if (!parts[2].Equals("phys", StringComparison.OrdinalIgnoreCase)) return null;
        int ei = FindCi(instance, "_engtype_");
        if (ei < 0 || ei + 9 > instance.Length) return null;
        string engineType = instance.Substring(ei + 9);
        if (engineType.Length == 0) return null;
        return engineType;
    }

    private static bool AdapterInstanceMatches(string instance, bool hasLuid, uint luidHigh, uint luidLow)
    {
        if (!hasLuid || string.IsNullOrEmpty(instance)) return false;
        string prefix = $"luid_0x{luidHigh:X8}_0x{luidLow:X8}_phys_0";
        return instance.Length >= prefix.Length && instance.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool AddCounter(IntPtr query, string path, out IntPtr counter)
    {
        uint st = PdhAddEnglishCounterW(query, path, IntPtr.Zero, out counter);
        if (st != 0)
        {
            counter = IntPtr.Zero;
            st = PdhAddCounterW(query, path, IntPtr.Zero, out counter);
        }
        return st == 0 && counter != IntPtr.Zero;
    }

    private static List<(string Name, double Value)> ReadCounterArray(IntPtr counter)
    {
        uint size = 0;
        uint count = 0;
        uint st = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, ref count, IntPtr.Zero);
        if (st != PDH_MORE_DATA || size == 0) return null;
        IntPtr buf = HeapAllocBytes(size);
        if (buf == IntPtr.Zero) return null;
        var outList = new List<(string, double)>();
        st = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, ref count, buf);
        if (st == 0)
        {
            int itemSize = sizeof(PdhItem);
            for (int i = 0; i < (int)count; i++)
            {
                PdhItem item = *(PdhItem*)((byte*)buf + i * itemSize);
                if (item.Status != 0 && item.Status != 1) continue;
                string name = item.Name == null ? "" : PwstrToString(item.Name);
                outList.Add((name, item.Value));
            }
        }
        HeapFreePtr(buf);
        return outList.Count == 0 ? null : outList;
    }

    // ── ADL PMLog emit ───────────────────────────────────────────────────────

    private static void EmitAdlLog(Sink sink, string group, byte* logPtr)
    {
        // Layout: int size at 0, then 256 * SingleSensor { int supported; int value; } starting at 4.
        int baseOff = 4;
        bool Sup(int i) => i >= 0 && i < ADL_PMLOG_MAX_SENSORS && *(int*)(logPtr + baseOff + i * 8) != 0;
        double Val(int i) => i >= 0 && i < ADL_PMLOG_MAX_SENSORS ? *(int*)(logPtr + baseOff + i * 8 + 4) : 0.0;

        if (Sup(8)) sink.Add(group, "GPU Temperature", "°C", Val(8));
        if (Sup(9)) sink.Add(group, "GPU Memory Junction Temperature", "°C", Val(9));
        if (Sup(27)) sink.Add(group, "GPU Hot Spot Temperature", "°C", Val(27));
        if (Sup(1)) sink.Add(group, "GPU Clock", "MHz", Val(1));
        if (Sup(2)) sink.Add(group, "GPU Memory Clock", "MHz", Val(2));
        if (Sup(19)) sink.Add(group, "GPU Utilization", "%", Val(19));
        if (Sup(20)) sink.Add(group, "GPU Memory Controller Utilization", "%", Val(20));
        if (Sup(14)) sink.Add(group, "GPU Fan", "RPM", Val(14));
        if (Sup(15)) sink.Add(group, "GPU Fan PWM", "%", Val(15));
        if (Sup(21)) sink.Add(group, "GPU Core Voltage (VDDCR_GFX)", "V", Val(21) / 1000.0);
        if (Sup(23)) sink.Add(group, "GPU ASIC Power", "W", Val(23));
        if (Sup(73))
        {
            double board = Val(73);
            sink.Add(group, "Total Graphics Power (TGP)", "W", board);
            sink.Add(group, "GPU PPT", "W", board);
        }
        else if (Sup(23))
        {
            double p = Val(23);
            sink.Add(group, "Total Graphics Power (TGP)", "W", p);
            sink.Add(group, "GPU PPT", "W", p);
        }
        if (Sup(40))
        {
            double[] speeds = { 2.5, 5.0, 8.0, 16.0, 32.0 };
            int idx = (int)Val(40);
            if (idx >= 0 && idx < speeds.Length) sink.Add(group, "PCIe Link Speed", "GT/s", speeds[idx]);
        }
        if (Sup(41)) sink.Add(group, "PCIe Link Width", "lanes", Val(41));
    }

    // ── State ────────────────────────────────────────────────────────────────

    private AdlApi? _adlApi;
    private IntPtr _adlContext;
    private int _adlAdapter = -1;
    private bool _adlReady;
    private string _gpuName = "GPU";
    private string _group = "dGPU [#0]: GPU";

    private IntPtr _dxgiAdapter;
    private bool _dxgiReady;
    private bool _hasLuid;
    private uint _luidHigh;
    private uint _luidLow;

    public bool HasLuid => _hasLuid;
    public uint LuidHigh => _luidHigh;
    public uint LuidLow => _luidLow;
    private double _dxgiDedicatedMb;
    private double _dxgiSharedMb;

    private IntPtr _pdhQuery;
    private IntPtr _pdhEngineCounter;
    private IntPtr _pdhDedicatedCounter;
    private IntPtr _pdhSharedCounter;
    private IntPtr _pdhCommittedCounter;
    private bool _hasPdhEngine;
    private bool _hasPdhDedicated;
    private bool _hasPdhShared;
    private bool _hasPdhCommitted;

    private GpuSensors() { }

    public static GpuSensors Create()
    {
        try
        {
            var g = new GpuSensors();
            g.InitAdl();
            g.InitDxgi();
            g.InitPdh();
            if (!string.IsNullOrEmpty(g._gpuName)) g._group = $"dGPU [#0]: {g._gpuName}";
            return g;
        }
        catch
        {
            return null;
        }
    }

    private void InitPdh()
    {
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out IntPtr query) != 0 || query == IntPtr.Zero) return;
            bool e = AddCounter(query, "\\GPU Engine(*)\\Utilization Percentage", out IntPtr cEngine);
            bool d = AddCounter(query, "\\GPU Adapter Memory(*)\\Dedicated Usage", out IntPtr cDedicated);
            bool s = AddCounter(query, "\\GPU Adapter Memory(*)\\Shared Usage", out IntPtr cShared);
            bool c = AddCounter(query, "\\GPU Adapter Memory(*)\\Total Committed", out IntPtr cCommitted);
            if (!(e || d || s || c))
            {
                PdhCloseQuery(query);
                return;
            }
            _pdhQuery = query;
            _hasPdhEngine = e;
            _hasPdhDedicated = d;
            _hasPdhShared = s;
            _hasPdhCommitted = c;
            _pdhEngineCounter = cEngine;
            _pdhDedicatedCounter = cDedicated;
            _pdhSharedCounter = cShared;
            _pdhCommittedCounter = cCommitted;
            PdhCollectQueryData(_pdhQuery);
        }
        catch
        {
            // ignore PDH failures
        }
    }

    private void InitAdl()
    {
        try
        {
            IntPtr module = LoadLibraryW("atiadlxx.dll");
            if (module == IntPtr.Zero) module = LoadLibraryW("atiadlxy.dll");
            if (module == IntPtr.Zero) return;
            IntPtr pCreate = GetProcAddress(module, "ADL2_Main_Control_Create");
            if (pCreate == IntPtr.Zero) return;

            AdlApi api = default;
            api.Module = module;
            api.MainControlDestroy = (delegate* unmanaged[Cdecl]<IntPtr, int>)(void*)GetProcAddress(module, "ADL2_Main_Control_Destroy");
            api.AdapterCountGet = (delegate* unmanaged[Cdecl]<IntPtr, int*, int>)(void*)GetProcAddress(module, "ADL2_Adapter_NumberOfAdapters_Get");
            api.AdapterInfoGet = (delegate* unmanaged[Cdecl]<IntPtr, void*, int, int>)(void*)GetProcAddress(module, "ADL2_Adapter_AdapterInfo_Get");
            api.AdapterActiveGet = (delegate* unmanaged[Cdecl]<IntPtr, int, int*, int>)(void*)GetProcAddress(module, "ADL2_Adapter_Active_Get");
            api.QueryPmLogGet = (delegate* unmanaged[Cdecl]<IntPtr, int, PmLogBlock*, int>)(void*)GetProcAddress(module, "ADL2_New_QueryPMLogData_Get");
            api.MemoryInfoX4Get = (delegate* unmanaged[Cdecl]<IntPtr, int, void*, int>)(void*)GetProcAddress(module, "ADL2_Adapter_MemoryInfoX4_Get");
            api.DedicatedVramUsageGet = (delegate* unmanaged[Cdecl]<IntPtr, int, int*, int>)(void*)GetProcAddress(module, "ADL2_Adapter_DedicatedVRAMUsage_Get");

            var mainControlCreate = (delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr*, int>)pCreate;
            IntPtr ctx = IntPtr.Zero;
            delegate* unmanaged[Cdecl]<int, IntPtr> allocFn = &AdlAlloc;
            if (mainControlCreate((IntPtr)allocFn, 1, &ctx) != 0 || ctx == IntPtr.Zero) return;
            _adlContext = ctx;
            _adlApi = api;

            int count = 0;
            bool countOk = api.AdapterCountGet != null && api.AdapterCountGet(ctx, &count) == 0;
            if (!countOk || count <= 0) return;
            int itemSize = sizeof(AdapterInfo);
            nuint total = (nuint)(itemSize * count);
            IntPtr buf = HeapAllocBytes(total);
            if (buf == IntPtr.Zero) return;
            bool infoOk = api.AdapterInfoGet != null && api.AdapterInfoGet(ctx, (void*)buf, (int)total) == 0;
            if (infoOk)
            {
                for (int i = 0; i < count; i++)
                {
                    AdapterInfo* a = (AdapterInfo*)((byte*)buf + i * itemSize);
                    int active = 0;
                    if (api.AdapterActiveGet != null) api.AdapterActiveGet(ctx, a->AdapterIndex, &active);
                    string pnp = AnsiFixed(a->PnpString, ADL_MAX_PATH);
                    bool isAmd = a->VendorId == 1002 || pnp.ToLowerInvariant().Contains("ven_1002");
                    if (a->Present != 0 && active != 0 && isAmd)
                    {
                        _adlAdapter = a->AdapterIndex;
                        string name = AnsiFixed(a->AdapterName, ADL_MAX_PATH);
                        if (!string.IsNullOrEmpty(name)) _gpuName = name;
                        break;
                    }
                }
            }
            HeapFreePtr(buf);
            if (_adlAdapter >= 0) _adlReady = true;
        }
        catch
        {
            // ignore ADL failures
        }
    }

    private void InitDxgi()
    {
        try
        {
            Guid iidFactory = IidIdxgiFactory1;
            if (CreateDXGIFactory1(ref iidFactory, out IntPtr factory) != 0 || factory == IntPtr.Zero) return;
            int bestScore = -1;
            for (uint i = 0; i < 16; i++)
            {
                var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)VtblFn(factory, 12);
                IntPtr adapter1 = IntPtr.Zero;
                if (enumAdapters1(factory, i, &adapter1) != 0 || adapter1 == IntPtr.Zero) break;
                var qi = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)VtblFn(adapter1, 0);
                Guid iidAdapter3 = IidIdxgiAdapter3;
                IntPtr adapter3 = IntPtr.Zero;
                int hr = qi(adapter1, &iidAdapter3, &adapter3);
                ComRelease(adapter1);
                if (hr != 0 || adapter3 == IntPtr.Zero) continue;
                var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, DxgiAdapterDesc1*, int>)VtblFn(adapter3, 10);
                DxgiAdapterDesc1 desc = default;
                bool keep = false;
                if (getDesc1(adapter3, &desc) == 0 && (desc.Flags & 2) == 0)
                {
                    // Prefer a discrete AMD or NVIDIA adapter over an Intel iGPU.
                    int score = desc.VendorId == 0x1002 || desc.VendorId == 0x10DE ? 2
                        : desc.VendorId == 0x8086 ? 1 : 0;
                    if (score > bestScore)
                    {
                        if (_dxgiAdapter != IntPtr.Zero) ComRelease(_dxgiAdapter);
                        _dxgiAdapter = adapter3;
                        _dxgiReady = true;
                        _hasLuid = true;
                        _luidLow = desc.AdapterLuid.LowPart;
                        _luidHigh = (uint)desc.AdapterLuid.HighPart;
                        _dxgiDedicatedMb = (double)desc.DedicatedVideoMemory / 1048576.0;
                        _dxgiSharedMb = (double)desc.SharedSystemMemory / 1048576.0;
                        string dn = Utf16Fixed(desc.Description, 128);
                        if (!string.IsNullOrEmpty(dn) && (!_adlReady || string.IsNullOrEmpty(_gpuName)))
                        {
                            _gpuName = dn;
                            _group = $"dGPU [#0]: {_gpuName}";
                        }
                        bestScore = score;
                        keep = true;
                    }
                }
                if (!keep) ComRelease(adapter3);
            }
            ComRelease(factory);
        }
        catch
        {
            // ignore DXGI failures
        }
    }

    public void Read(Sink sink, RtssSample rtss)
    {
        try
        {
            if (_adlReady || _dxgiReady) Emit(sink, rtss);
        }
        catch
        {
            // never throw out of Read
        }
    }

    private void Emit(Sink sink, RtssSample rtss)
    {
        if (string.IsNullOrEmpty(_gpuName) || _gpuName == "GPU")
            _group = $"dGPU [#0]: {_gpuName}";

        double adlMemTotalMb = double.NaN;
        double adlMemUsedMb = double.NaN;
        double dedicatedUsedPdh = double.NaN;
        double sharedUsedPdh = double.NaN;
        double committedPdh = double.NaN;

        var engines = new List<(string Key, double Value)>();

        if (_pdhQuery != IntPtr.Zero && PdhCollectQueryData(_pdhQuery) == 0)
        {
            if (_hasPdhEngine)
            {
                var rows = ReadCounterArray(_pdhEngineCounter);
                if (rows != null)
                {
                    foreach (var (name, raw) in rows)
                    {
                        string eng = EngineMatchesAdapter(name, _hasLuid, _luidHigh, _luidLow);
                        if (eng == null) continue;
                        string key = eng.ToLowerInvariant();
                        double v = raw;
                        if (v < 0.0) v = 0.0;
                        if (v > 100.0) v = 100.0;
                        int slot = engines.FindIndex(e => e.Key == key);
                        if (slot >= 0)
                        {
                            var cur = engines[slot];
                            engines[slot] = (cur.Key, cur.Value + v);
                        }
                        else engines.Add((key, v));
                    }
                }
            }
            if (_hasPdhDedicated)
            {
                var rows = ReadCounterArray(_pdhDedicatedCounter);
                if (rows != null)
                {
                    double total = 0.0; bool any = false;
                    foreach (var (name, v) in rows)
                    {
                        if (AdapterInstanceMatches(name, _hasLuid, _luidHigh, _luidLow)) { total += v; any = true; }
                    }
                    if (any) dedicatedUsedPdh = total / 1048576.0;
                }
            }
            if (_hasPdhShared)
            {
                var rows = ReadCounterArray(_pdhSharedCounter);
                if (rows != null)
                {
                    double total = 0.0; bool any = false;
                    foreach (var (name, v) in rows)
                    {
                        if (AdapterInstanceMatches(name, _hasLuid, _luidHigh, _luidLow)) { total += v; any = true; }
                    }
                    if (any) sharedUsedPdh = total / 1048576.0;
                }
            }
            if (_hasPdhCommitted)
            {
                var rows = ReadCounterArray(_pdhCommittedCounter);
                if (rows != null)
                {
                    double total = 0.0; bool any = false;
                    foreach (var (name, v) in rows)
                    {
                        if (AdapterInstanceMatches(name, _hasLuid, _luidHigh, _luidLow)) { total += v; any = true; }
                    }
                    if (any) committedPdh = total / 1048576.0;
                }
            }
        }

        if (_adlContext != IntPtr.Zero && _adlAdapter >= 0 && _adlApi.HasValue)
        {
            AdlApi api = _adlApi.Value;
            if (api.MemoryInfoX4Get != null)
            {
                IntPtr raw = HeapAllocBytes(1024);
                if (raw != IntPtr.Zero)
                {
                    new Span<byte>((void*)raw, 1024).Clear();
                    if (api.MemoryInfoX4Get(_adlContext, _adlAdapter, (void*)raw) == 0)
                    {
                        long bytes = *(long*)raw;
                        if (bytes > 64L * 1024 * 1024 && bytes < 1024L * 1024 * 1024 * 1024)
                            adlMemTotalMb = (double)bytes / 1048576.0;
                    }
                    HeapFreePtr(raw);
                }
            }
            if (api.DedicatedVramUsageGet != null)
            {
                int vram = 0;
                if (api.DedicatedVramUsageGet(_adlContext, _adlAdapter, &vram) == 0 && vram >= 0)
                    adlMemUsedMb = (double)vram;
            }
            if (api.QueryPmLogGet != null)
            {
                // Size = 4 + 256 * 8 = 2052 bytes.
                byte* logBuf = stackalloc byte[2052];
                new Span<byte>(logBuf, 2052).Clear();
                *(int*)logBuf = 2052;
                if (api.QueryPmLogGet(_adlContext, _adlAdapter, (PmLogBlock*)logBuf) == 0)
                    EmitAdlLog(sink, _group, logBuf);
            }
        }

        double localTotal = double.NaN;
        double nonLocalTotal = double.NaN;
        if (_dxgiAdapter != IntPtr.Zero)
        {
            var qvmi = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, DxgiQueryVideoMemoryInfo*, int>)VtblFn(_dxgiAdapter, 14);
            DxgiQueryVideoMemoryInfo local = default;
            if (qvmi(_dxgiAdapter, 0, 0, &local) == 0) localTotal = (double)local.Budget / 1048576.0;
            DxgiQueryVideoMemoryInfo nonLocal = default;
            if (qvmi(_dxgiAdapter, 0, 1, &nonLocal) == 0) nonLocalTotal = (double)nonLocal.Budget / 1048576.0;
        }

        double dedicatedUsed = !double.IsNaN(dedicatedUsedPdh) ? dedicatedUsedPdh : adlMemUsedMb;
        double dedicatedTotal = !double.IsNaN(localTotal) ? localTotal : _dxgiDedicatedMb;
        double sharedUsed = sharedUsedPdh;
        double sharedTotal = !double.IsNaN(nonLocalTotal) ? nonLocalTotal : _dxgiSharedMb;

        if (dedicatedTotal > 0.0)
        {
            double used = double.IsNaN(dedicatedUsed) ? 0.0 : dedicatedUsed;
            sink.Add(_group, "D3D Dedicated Memory Total", "MB", dedicatedTotal);
            sink.Add(_group, "D3D Dedicated Memory Used", "MB", used);
            sink.Add(_group, "D3D Dedicated Memory Free", "MB", Math.Max(dedicatedTotal - used, 0.0));
            sink.Add(_group, "GPU D3D Memory Dedicated", "MB", used);
        }
        if (!double.IsNaN(sharedUsed))
            sink.Add(_group, "GPU D3D Memory Dynamic", "MB", sharedUsed);
        if (sharedTotal > 0.0 && !double.IsNaN(sharedUsed))
        {
            sink.Add(_group, "D3D Shared Memory Total", "MB", sharedTotal);
            sink.Add(_group, "D3D Shared Memory Used", "MB", sharedUsed);
            sink.Add(_group, "D3D Shared Memory Free", "MB", Math.Max(sharedTotal - sharedUsed, 0.0));
        }

        double memTotal = adlMemTotalMb > 0.0 ? adlMemTotalMb : _dxgiDedicatedMb;
        double memUsed = adlMemUsedMb >= 0.0 ? adlMemUsedMb : dedicatedUsed;
        if (memTotal > 0.0)
        {
            double used = double.IsNaN(memUsed) ? 0.0 : memUsed;
            if (used > memTotal) used = memTotal;
            sink.Add(_group, "GPU Memory Total", "MB", memTotal);
            sink.Add(_group, "GPU Memory Used", "MB", used);
            sink.Add(_group, "GPU Memory Free", "MB", Math.Max(memTotal - used, 0.0));
            sink.Add(_group, "GPU Memory Usage", "%", used * 100.0 / memTotal);
        }

        if (!double.IsNaN(dedicatedUsedPdh)) sink.Add(_group, "GPU Adapter Memory Dedicated", "MB", dedicatedUsedPdh);
        if (!double.IsNaN(sharedUsedPdh)) sink.Add(_group, "GPU Adapter Memory Shared", "MB", sharedUsedPdh);
        if (!double.IsNaN(committedPdh)) sink.Add(_group, "GPU Adapter Memory Committed", "MB", committedPdh);

        double d3d3d = 0.0;
        bool anyEngine = false;
        foreach (var (eng, rawV) in engines)
        {
            double v = Math.Min(Math.Max(rawV, 0.0), 100.0);
            string label = EngineLabel(eng);
            if (label != null)
            {
                sink.Add(_group, label, "%", v);
                anyEngine = true;
            }
            if (eng.Equals("3d", StringComparison.OrdinalIgnoreCase)) d3d3d = v;
            string hw = HwinfoEngineLabel(eng);
            if (hw != null) sink.Add(_group, hw, "%", v);
        }
        if (anyEngine) sink.Add(_group, "GPU D3D Usage", "%", d3d3d);

        double fps = rtss != null && rtss.Active ? rtss.Fps : 0.0;
        sink.Add(_group, "Framerate", "FPS", fps);
    }
}
