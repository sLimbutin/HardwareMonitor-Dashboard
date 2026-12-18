// Port of bridge/cpu.rs: CPU sensors through signed PawnIO modules
// (SMN temperature registers, RyzenSMU power/voltage/clock table, package energy,
// effective clocks from APERF/MPERF and usage).
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareMonitor.Bridge;

public sealed class CpuSensors
{
    private const uint MSR_APERF = 0xC00000E8;
    private const uint MSR_MPERF = 0xC00000E7;
    private const uint MSR_P0 = 0xC0010064;
    private const uint MSR_PWR_UNIT = 0xC0010299;
    private const uint MSR_HARDWARE_PSTATE_STATUS = 0xC0010293;
    private const uint MSR_CORE_ENERGY_STAT = 0xC001029A;
    private const uint MSR_PKG_ENERGY_STAT = 0xC001029B;

    private static readonly string[] PERF_LABELS =
    {
        "perf #1/1", "perf #1/2", "perf #2/3", "perf #5/6", "perf #4/5", "perf #3/4", "perf #6/7",
        "perf #7/8",
    };

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, byte[] buffer, uint len, out uint ret);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(uint relationshipType, byte[] buffer, ref uint returnedLength);

    private static readonly Stopwatch Start = Stopwatch.StartNew();

    private static double Now() => Start.Elapsed.TotalSeconds;

    private static int FindCi(string hay, string needle)
    {
        return AsciiLower(hay).IndexOf(AsciiLower(needle), StringComparison.Ordinal);
    }

    private static string AsciiLower(string s)
    {
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] >= 'A' && chars[i] <= 'Z') chars[i] = (char)(chars[i] + 32);
        }
        return new string(chars);
    }

    private static bool EndsWithCi(string s, string suffix)
    {
        return s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
    }

    /// CPU name as HWiNFO shows it, for example "AMD Ryzen 7 7800X3D".
    private static string CpuName()
    {
        string raw = (PawnIo.RegString("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", "ProcessorNameString") ?? "").Trim();
        if (raw.Length == 0) return "CPU";
        string n = raw;
        int idx = FindCi(n, "-core processor");
        if (idx >= 0)
        {
            int cut = idx;
            while (cut > 0 && n[cut - 1] >= '0' && n[cut - 1] <= '9') cut--;
            if (cut < idx)
            {
                while (cut > 0 && n[cut - 1] == ' ') cut--;
                n = n.Substring(0, cut);
            }
        }
        idx = FindCi(n, " w/ radeon");
        if (idx >= 0) n = n.Substring(0, idx);
        string trimmed = n.TrimEnd();
        string lower = AsciiLower(trimmed);
        int cut2 = trimmed.Length;
        if (lower.EndsWith(" processor", StringComparison.Ordinal)) cut2 = trimmed.Length - " processor".Length;
        else if (lower.EndsWith(" cpu", StringComparison.Ordinal)) cut2 = trimmed.Length - " cpu".Length;
        if (cut2 < 0) cut2 = 0;
        n = trimmed.Substring(0, cut2);
        return n.Trim();
    }

    private static int LeadingInt(string s)
    {
        int i = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
        if (i == 0) return -1;
        if (int.TryParse(s.Substring(0, i), NumberStyles.None, CultureInfo.InvariantCulture, out int v)) return v;
        return -1;
    }

    /// Reads the CPU family and model from the Windows processor identifier string.
    private static (int, int)? CpuFamilyModel()
    {
        string id = PawnIo.RegString("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", "Identifier");
        if (id == null) return null;
        int fi = FindCi(id, "family");
        if (fi < 0) return null;
        string rest = id.Substring(fi + 6).TrimStart();
        int fam = LeadingInt(rest);
        if (fam < 0) return null;
        int mi = FindCi(id, "model");
        if (mi < 0) return null;
        string rest2 = id.Substring(mi + 5).TrimStart();
        int mdl = LeadingInt(rest2);
        if (mdl < 0) return null;
        return fam > 0 ? (fam, mdl) : null;
    }

    private readonly LowLevel _low;
    private double _packageTemp;
    private double _socVoltage;
    private readonly string _enhancedGroup;
    private readonly string _cpuGroup;
    private readonly int _logical;
    private readonly int _phys;
    private readonly bool _smt;
    private double _p0Mhz;
    private readonly bool _zen4;
    private readonly bool _raphael;
    private readonly long[] _prevIdle;
    private readonly long[] _prevTotal;
    private readonly ulong[] _prevAperf;
    private readonly ulong[] _prevMperf;
    private readonly double[] _usage;
    private readonly double[] _effClock;
    private readonly int[] _coreLogical;
    private readonly int[] _cpuCore;
    private readonly int[] _cpuThread;
    private bool _pmReady;
    private uint _pmVersion;
    private float[] _pmValues;
    private double _lastPmRefresh;
    private double _lastCpuSample;
    private double _lastMsrSample;
    private double _energyBaseUnit;
    private uint _lastEnergy;
    private double _lastEnergyTime;
    private double _packagePower;
    private bool _hasEnergy;
    private readonly double[] _coreVid;
    private readonly double[] _coreRatio;
    private readonly double[] _coreClockMhz;
    private readonly double[] _corePower;
    private readonly uint[] _prevCoreEnergy;
    private double _lastCoreEnergyTime;
    private bool _hasCoreEnergy;
    private double _lastTctl;
    private double _lastVddcrSoc;

    public double PackageTemp => _packageTemp;
    public double SocVoltage => _socVoltage;

    private CpuSensors(LowLevel low, string enhancedGroup, string cpuGroup, int logical, bool zen4, bool raphael, int phys, bool smt)
    {
        _low = low;
        _enhancedGroup = enhancedGroup;
        _cpuGroup = cpuGroup;
        _logical = logical;
        _phys = phys;
        _smt = smt;
        _zen4 = zen4;
        _raphael = raphael;
        int coreSlots = Math.Max(phys, 1);
        _p0Mhz = 4000.0;
        _prevIdle = new long[logical];
        _prevTotal = new long[logical];
        _prevAperf = new ulong[logical];
        _prevMperf = new ulong[logical];
        _usage = new double[logical];
        _effClock = new double[logical];
        _coreLogical = new int[Math.Max(phys, 1)];
        _cpuCore = new int[logical];
        _cpuThread = new int[logical];
        _lastPmRefresh = -100.0;
        _lastCpuSample = -100.0;
        _lastMsrSample = -100.0;
        _energyBaseUnit = 0.015258789;
        _coreVid = new double[coreSlots];
        _coreRatio = new double[coreSlots];
        _coreClockMhz = new double[coreSlots];
        _corePower = new double[coreSlots];
        _prevCoreEnergy = new uint[coreSlots];
        _lastCoreEnergyTime = 0.0;
        _lastTctl = 0.0;
        _lastVddcrSoc = 0.0;
    }

    public static CpuSensors Create(LowLevel low)
    {
        try
        {
            string name = CpuName();
            string enhancedGroup = $"CPU [#0]: {name}: Enhanced";
            string cpuGroup = $"CPU [#0]: {name}";
            int logical = Math.Max(Environment.ProcessorCount, 1);
            bool smt = logical % 2 == 0 && logical > 1;
            int phys = smt ? logical / 2 : logical;
            bool zen4 = false, raphael = false;
            var fm = CpuFamilyModel();
            if (fm.HasValue)
            {
                int fam = fm.Value.Item1, mdl = fm.Value.Item2;
                zen4 = fam == 0x19;
                raphael = fam == 0x19 && mdl >= 0x60 && mdl <= 0x6F;
            }
            var s = new CpuSensors(low, enhancedGroup, cpuGroup, logical, zen4, raphael, phys, smt);
            s.BuildTopology();
            s._lastCoreEnergyTime = Now();

            ulong? p0 = low.ReadMsr(0, MSR_P0);
            if (p0.HasValue)
            {
                double f = (p0.Value & 0xFF) * 25.0;
                if (f >= 1500.0 && f <= 6000.0) s._p0Mhz = f;
            }
            ulong? unit = low.ReadMsr(0, MSR_PWR_UNIT);
            if (unit.HasValue)
            {
                int esu = (int)((unit.Value >> 8) & 0x1F);
                s._energyBaseUnit = Math.Pow(0.5, esu);
                ulong? en = low.ReadMsr(0, MSR_PKG_ENERGY_STAT);
                if (en.HasValue)
                {
                    s._lastEnergy = unchecked((uint)en.Value);
                    s._lastEnergyTime = Now();
                    s._hasEnergy = true;
                }
            }
            if (zen4) s.InitPmTable();
            return s;
        }
        catch
        {
            return null;
        }
    }

    private void InitPmTable()
    {
        var t = _low.ResolvePmTable();
        if (!t.HasValue) return;
        uint ver = t.Value.Item1;
        if ((ver & 0xFFFF_0000) != 0x0054_0000) return;
        _pmVersion = ver;
        if (RefreshPm())
        {
            _pmReady = true;
            _lastPmRefresh = Now();
        }
    }

    private bool RefreshPm()
    {
        float[] vals = _low.RefreshPmTable(512);
        if (vals == null) return false;
        _pmValues = vals;
        return true;
    }

    public void Read(Sink sink)
    {
        try
        {
            double t = Now();
            if (t - _lastCpuSample >= 0.1)
            {
                _lastCpuSample = t;
                SampleCpuUsage();
            }
            if (t - _lastMsrSample >= 0.25)
            {
                _lastMsrSample = t;
                SampleEffectiveClocks();
                SamplePackagePower();
                SampleCoreMsrs();
            }
            EmitUsage(sink);
            EmitCoreMsrs(sink);
            EmitEffectiveClocks(sink);
            if (_zen4) EmitTemps(sink);
            if (_pmReady)
            {
                if (t - _lastPmRefresh >= 0.25)
                {
                    _lastPmRefresh = t;
                    RefreshPm();
                }
                if (_pmValues != null) EmitPm(sink);
            }
        }
        catch
        {
            // never throw out of Read
        }
    }

    private void SampleCpuUsage()
    {
        int logical = _logical;
        int size = 48 * logical;
        byte[] buf = new byte[size];
        int rc = NtQuerySystemInformation(8, buf, (uint)size, out _);
        if (rc != 0) return;
        for (int i = 0; i < logical; i++)
        {
            int o = i * 48;
            long idle = BitConverter.ToInt64(buf, o);
            long kernel = BitConverter.ToInt64(buf, o + 8);
            long user = BitConverter.ToInt64(buf, o + 16);
            long total = kernel + user;
            if (_prevTotal[i] != 0 && total > _prevTotal[i] && idle >= _prevIdle[i])
            {
                long dt = total - _prevTotal[i];
                long di = idle - _prevIdle[i];
                double u = (dt - di) * 100.0 / dt;
                if (u < 0.0) u = 0.0;
                if (u > 100.0) u = 100.0;
                _usage[i] = u;
            }
            _prevIdle[i] = idle;
            _prevTotal[i] = total;
        }
    }

    private void SampleEffectiveClocks()
    {
        for (int i = 0; i < _logical; i++)
        {
            ulong? ap = _low.ReadMsr((uint)i, MSR_APERF);
            if (!ap.HasValue) continue;
            ulong? mp = _low.ReadMsr((uint)i, MSR_MPERF);
            if (!mp.HasValue) continue;
            if (_prevMperf[i] != 0 && mp.Value > _prevMperf[i] && ap.Value >= _prevAperf[i])
            {
                double ratio = (ap.Value - _prevAperf[i]) / (double)(mp.Value - _prevMperf[i]);
                double mhz = ratio * _p0Mhz;
                if (mhz >= 200.0 && mhz <= 6000.0) _effClock[i] = mhz;
            }
            _prevAperf[i] = ap.Value;
            _prevMperf[i] = mp.Value;
        }
    }

    private void BuildTopology()
    {
        for (int i = 0; i < _logical; i++)
        {
            if (_smt)
            {
                _cpuCore[i] = Math.Min(i / 2, Math.Max(_phys - 1, 0));
                _cpuThread[i] = i % 2;
            }
            else
            {
                _cpuCore[i] = Math.Min(i, Math.Max(_phys - 1, 0));
                _cpuThread[i] = 0;
            }
        }
        for (int c = 0; c < _phys; c++)
        {
            _coreLogical[c] = _smt ? Math.Min(c * 2, Math.Max(_logical - 1, 0)) : c;
        }
        // Refine with the Windows topology (relation type 0 = RelationProcessorCore).
        uint len = 0;
        GetLogicalProcessorInformationEx(0, null, ref len);
        if (len == 0) return;
        byte[] buf = new byte[len];
        if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return;
        int n = Math.Min((int)len, buf.Length);
        int off = 0;
        int coreIdx = 0;
        int logical = _logical;
        while (off + 48 <= n && coreIdx < _phys)
        {
            int rel = BitConverter.ToInt32(buf, off);
            int sz = BitConverter.ToInt32(buf, off + 4);
            if (sz <= 0) break;
            if (rel == 0)
            {
                short groupCount = BitConverter.ToInt16(buf, off + 30);
                if (groupCount > 0)
                {
                    ulong mask = BitConverter.ToUInt64(buf, off + 32);
                    int first = -1;
                    int thread = 0;
                    for (int b = 0; b < 64; b++)
                    {
                        if ((mask & (1UL << b)) == 0) continue;
                        if (first < 0) first = b;
                        if (b < logical)
                        {
                            _cpuCore[b] = coreIdx;
                            _cpuThread[b] = thread;
                            thread++;
                        }
                    }
                    if (first >= 0 && first < logical && coreIdx < _coreLogical.Length) _coreLogical[coreIdx] = first;
                    coreIdx++;
                }
            }
            off += sz;
        }
    }

    private void SampleCoreMsrs()
    {
        double t = Now();
        double dt = t - _lastCoreEnergyTime;
        int cores = Math.Min(_phys, _coreVid.Length);
        for (int c = 0; c < cores; c++)
        {
            uint lp = unchecked((uint)_coreLogical[c]);
            ulong? ps = _low.ReadMsr(lp, MSR_HARDWARE_PSTATE_STATUS);
            if (ps.HasValue)
            {
                double vid = (double)((ps.Value >> 14) & 0xFF);
                // Zen4 (Raphael and newer) reports the current VID directly as 6.25 mV steps;
                // earlier families use the 1.55 V minus VID offset formula.
                double v = _raphael ? 0.00625 * vid : 1.550 - 0.00625 * vid;
                if (v > 0.2 && v < 2.0) _coreVid[c] = v;
                double dfs = (double)((ps.Value >> 8) & 0x3F);
                double fid = (double)(ps.Value & 0xFF);
                if (dfs > 0.0 && fid > 0.0)
                {
                    double ratio = fid / dfs * 2.0;
                    if (ratio > 2.0 && ratio < 80.0)
                    {
                        _coreRatio[c] = ratio;
                        _coreClockMhz[c] = ratio * 100.0;
                    }
                }
            }
            ulong? en = _low.ReadMsr(lp, MSR_CORE_ENERGY_STAT);
            if (en.HasValue)
            {
                uint cur = unchecked((uint)en.Value);
                uint prev = _prevCoreEnergy[c];
                if (prev != 0 && _hasCoreEnergy && dt > 0.1)
                {
                    long delta = cur >= prev ? (long)(cur - prev) : (long)(0xFFFF_FFFFu - prev) + cur;
                    double w = delta * _energyBaseUnit / dt;
                    if (w >= 0.0 && w < 200.0) _corePower[c] = w;
                }
                _prevCoreEnergy[c] = cur;
            }
        }
        if (dt > 0.1)
        {
            _lastCoreEnergyTime = t;
            _hasCoreEnergy = true;
        }
    }

    private void SamplePackagePower()
    {
        if (!_hasEnergy) return;
        ulong? en = _low.ReadMsr(0, MSR_PKG_ENERGY_STAT);
        if (!en.HasValue) return;
        uint cur = unchecked((uint)en.Value);
        double t = Now();
        double dt = t - _lastEnergyTime;
        if (dt < 0.1) return;
        long delta = cur >= _lastEnergy ? (long)(cur - _lastEnergy) : (long)(0xFFFF_FFFFu - _lastEnergy) + cur;
        double w = delta * _energyBaseUnit / dt;
        if (w >= 0.0 && w < 1000.0) _packagePower = w;
        _lastEnergy = cur;
        _lastEnergyTime = t;
    }

    private void EmitUsage(Sink sink)
    {
        double sum = 0.0;
        double max = 0.0;
        for (int i = 0; i < _logical; i++)
        {
            int core = _cpuCore[i];
            int thread = _cpuThread[i];
            sink.Add(_cpuGroup, FormattableString.Invariant($"Core {core} T{thread} Usage"), "%", _usage[i]);
            sum += _usage[i];
            if (_usage[i] > max) max = _usage[i];
        }
        sink.Add(_cpuGroup, "Total CPU Usage", "%", sum / _logical);
        sink.Add(_cpuGroup, "Max CPU/Thread Usage", "%", max);
    }

    private void EmitCoreMsrs(Sink sink)
    {
        int cores = Math.Min(_phys, _coreVid.Length);
        double maxClock = 0.0;
        for (int c = 0; c < cores; c++)
        {
            if (_coreVid[c] > 0.0)
            {
                sink.Add(_cpuGroup, FormattableString.Invariant($"Core {c} VID"), "V", _coreVid[c]);
            }
            if (_coreRatio[c] > 0.0)
            {
                sink.Add(_cpuGroup, FormattableString.Invariant($"Core {c} Ratio"), "x", _coreRatio[c]);
                string perf = c < PERF_LABELS.Length ? PERF_LABELS[c] : FormattableString.Invariant($"perf #{c + 1}/{c + 1}");
                sink.Add(_cpuGroup, FormattableString.Invariant($"Core {c} Clock ({perf})"), "MHz", _coreClockMhz[c]);
            }
            if (_coreClockMhz[c] > maxClock) maxClock = _coreClockMhz[c];
            if (_corePower[c] > 0.001)
            {
                sink.Add(_enhancedGroup, FormattableString.Invariant($"Core {c} Power"), "W", _corePower[c]);
            }
        }
        sink.Add(_cpuGroup, "Bus Clock", "MHz", 100.0);
        if (maxClock > 0.0) sink.Add(_enhancedGroup, "L3 Cache (CCD1)", "MHz", maxClock);
    }

    private void EmitEffectiveClocks(Sink sink)
    {
        double sum = 0.0;
        int cnt = 0;
        for (int i = 0; i < _logical; i++)
        {
            int core = _cpuCore[i];
            int thread = _cpuThread[i];
            double v = _effClock[i];
            sink.Add(_cpuGroup, FormattableString.Invariant($"Core {core} T{thread} Effective Clock"), "MHz", v);
            if (v > 0.0)
            {
                sum += v;
                cnt++;
            }
        }
        double avg = cnt > 0 ? sum / cnt : 0.0;
        sink.Add(_cpuGroup, "Average Effective Clock", "MHz", avg);
    }

    private void EmitTemps(Sink sink)
    {
        uint? raw = _low.ReadSmn(0x00059800);
        if (raw.HasValue)
        {
            double t = ((raw.Value >> 21)) * 0.125;
            if ((raw.Value & 0x80000) != 0 || (raw.Value & 0x30000) == 0x30000) t -= 49.0;
            if (t > 0.0 && t < 125.0)
            {
                _lastTctl = t;
                _packageTemp = t;
                sink.Add(_enhancedGroup, "CPU (Tctl/Tdie)", "\u00B0C", t);
            }
        }
        uint? raw2 = _low.ReadSmn(0x00059B08);
        if (raw2.HasValue && (raw2.Value & 0x800) != 0)
        {
            double t = (raw2.Value & 0x7FF) * 0.125 - 49.0;
            if (t > 0.0 && t < 125.0) sink.Add(_enhancedGroup, "CPU CCD1 (Tdie)", "\u00B0C", t);
        }
    }

    private double Pm(int idx, double min, double max)
    {
        float[] vals = _pmValues;
        if (vals == null) return double.NaN;
        if (idx < 0 || idx >= vals.Length) return double.NaN;
        double v = vals[idx];
        if (!double.IsFinite(v) || v < min || v > max) return double.NaN;
        return v;
    }

    private void EmitPm(Sink sink)
    {
        string g = _enhancedGroup;
        if (_pmVersion == 0x00540104)
        {
            double pkg = _packagePower > 0.1 ? _packagePower : Pm(26, 0.5, 400.0);
            sink.Add(g, "CPU Package Power", "W", pkg);
            sink.Add(g, "CPU PPT", "W", Pm(3, 0.5, 400.0));
            sink.Add(g, "CPU IOD Hotspot", "\u00B0C", Pm(11, 5.0, 125.0));
            double vdd = Pm(47, 0.3, 2.5);
            double soc = Pm(52, 0.3, 2.5);
            if (double.IsNaN(soc)) soc = Pm(82, 0.3, 2.5);
            double misc = Pm(57, 0.3, 2.5);
            if (!double.IsNaN(soc) && soc > 0.1)
            {
                _lastVddcrSoc = soc;
                _socVoltage = soc;
            }
            sink.Add(g, "CPU VDDCR_VDD Voltage (SVI3 TFN)", "V", vdd);
            sink.Add(g, "CPU VDDCR_SOC Voltage (SVI3 TFN)", "V", soc);
            sink.Add(g, "CPU VDD_MISC Voltage (SVI3 TFN)", "V", misc);
            sink.Add(g, "CPU Core Voltage (SVI3 TFN)", "V", Pm(301, 0.3, 2.5));
            double coreP = Pm(20, 0.1, 300.0);
            double socP = Pm(21, 0.1, 300.0);
            double miscP = Pm(22, 0.05, 100.0);
            sink.Add(g, "CPU Core Power (SVI3 TFN)", "W", coreP);
            sink.Add(g, "CPU SoC Power (SVI3 TFN)", "W", socP);
            if (!double.IsNaN(coreP) && !double.IsNaN(socP) && !double.IsNaN(miscP))
            {
                sink.Add(g, "Core+SoC+MISC Power (SVI3 TFN)", "W", coreP + socP + miscP);
            }
            if (!double.IsNaN(coreP) && !double.IsNaN(vdd) && vdd > 0.1)
            {
                sink.Add(g, "CPU Core Current (SVI3 TFN)", "A", coreP / vdd);
            }
            if (!double.IsNaN(socP) && !double.IsNaN(soc) && soc > 0.1)
            {
                sink.Add(g, "SoC Current (SVI3 TFN)", "A", socP / soc);
            }
            if (!double.IsNaN(miscP) && !double.IsNaN(misc) && misc > 0.1)
            {
                sink.Add(g, "MISC Current (SVI3 TFN)", "A", miscP / misc);
            }
            sink.Add(g, "CPU TDC", "A", Pm(48, 0.1, 1000.0));
            sink.Add(g, "CPU EDC", "A", Pm(49, 0.1, 1000.0));
            sink.Add(g, "Infinity Fabric Clock (FCLK)", "MHz", Pm(70, 100.0, 5000.0));
            sink.Add(g, "Memory Controller Clock (UCLK)", "MHz", Pm(78, 100.0, 5000.0));
            double tempSum = 0.0;
            int tempCount = 0;
            for (int c = 0; c < 8; c++)
            {
                double ct = Pm(309 + c, 5.0, 125.0);
                sink.Add(g, FormattableString.Invariant($"Core{c} (CCD1)"), "\u00B0C", ct);
                if (!double.IsNaN(ct))
                {
                    tempSum += ct;
                    tempCount++;
                }
                double ghz = Pm(317 + c, 0.5, 6.5);
                if (!double.IsNaN(ghz))
                {
                    sink.Add(g, FormattableString.Invariant($"Core{c} Clock (CCD1)"), "MHz", ghz * 1000.0);
                }
            }
            if (tempCount > 0) sink.Add(g, "CPU Die (average)", "\u00B0C", tempSum / tempCount);
        }
        else if (_pmVersion == 0x00540004)
        {
            sink.Add(g, "CPU Package Power", "W", Pm(26, 0.5, 400.0));
            sink.Add(g, "CPU PPT", "W", Pm(3, 0.5, 400.0));
            sink.Add(g, "CPU IOD Hotspot", "\u00B0C", Pm(211, 5.0, 125.0));
            sink.Add(g, "CPU TDC", "A", Pm(48, 0.0, 500.0));
            sink.Add(g, "CPU EDC", "A", Pm(49, 0.0, 1000.0));
            sink.Add(g, "CPU VDDCR_VDD Voltage (SVI3 TFN)", "V", Pm(47, 0.3, 2.5));
            sink.Add(g, "CPU VDDCR_SOC Voltage (SVI3 TFN)", "V", Pm(52, 0.3, 2.5));
            sink.Add(g, "CPU VDD_MISC Voltage (SVI3 TFN)", "V", Pm(57, 0.3, 2.5));
            sink.Add(g, "Infinity Fabric Clock (FCLK)", "MHz", Pm(70, 100.0, 5000.0));
            sink.Add(g, "Memory Clock", "MHz", Pm(78, 100.0, 5000.0));
            sink.Add(g, "L3 Cache (CCD1)", "\u00B0C", Pm(539, 5.0, 125.0));
        }
    }
}
