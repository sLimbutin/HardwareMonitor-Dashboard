// AMD Family 10h-16h CPU sensors through the signed PawnIO AMDFamily10 module:
// Tctl temperature, per-core clocks and voltages, C-state residency and usage.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HardwareMonitor.Bridge;

public sealed class AmdLegacyCpuSensors
{
    private const uint MSR_K10_COFVID_STATUS = 0xC0010071;
    private const uint MISCCTL_REPORTED_TEMPERATURE_CTL = 0xA4;
    private const uint MISCCTL_CLOCK_POWER_TIMING_CTL_0 = 0xD4;
    private const uint SMU_REPORTED_TEMP_CTRL_OFFSET = 0xD8200CA4;

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, byte[] buffer, uint len, out uint ret);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(uint relationshipType, byte[] buffer, ref uint returnedLength);

    private static readonly Stopwatch Start = Stopwatch.StartNew();
    private static double Now() => Start.Elapsed.TotalSeconds;

    private readonly LowLevel _low;
    private readonly string _cpuGroup;
    private readonly string _enhancedGroup;
    private readonly int _family;
    private readonly int _model;
    private readonly int _logical;
    private readonly int _phys;
    private readonly bool _smt;
    private readonly bool _isSvi2;
    private readonly bool _hasSmuTemperature;
    private readonly double _refClockMhz;
    private readonly int[] _coreLogical;
    private readonly int[] _cpuCore;
    private readonly int[] _cpuThread;
    private readonly long[] _prevIdle;
    private readonly long[] _prevTotal;
    private readonly double[] _usage;
    private readonly double[] _coreClock;
    private readonly double[] _coreVolt;
    private double _packageTemp;
    private double _lastCpuSample = -100.0;
    private double _lastMsrSample = -100.0;

    private AmdLegacyCpuSensors(LowLevel low, string name, int family, int model, int logical, int phys, bool smt)
    {
        _low = low;
        _cpuGroup = $"CPU [#0]: {name}";
        _enhancedGroup = $"CPU [#0]: {name}: Enhanced";
        _family = family;
        _model = model;
        _logical = logical;
        _phys = phys;
        _smt = smt;
        _isSvi2 = (family == 0x15 && model >= 0x10) || family == 0x16;
        _hasSmuTemperature = family == 0x15 && model >= 0x60 && model <= 0x7F;
        _refClockMhz = family == 0x12 || family == 0x14 ? 100.0 : 200.0;
        _coreLogical = new int[Math.Max(phys, 1)];
        _cpuCore = new int[logical];
        _cpuThread = new int[logical];
        _prevIdle = new long[logical];
        _prevTotal = new long[logical];
        _usage = new double[logical];
        _coreClock = new double[Math.Max(phys, 1)];
        _coreVolt = new double[Math.Max(phys, 1)];
    }

    public double PackageTemp => _packageTemp;

    public static AmdLegacyCpuSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasAmd10) return null;
            var fm = PawnIo.CpuFamilyModel();
            if (!fm.HasValue) return null;
            int family = fm.Value.Family, model = fm.Value.Model;
            if (family < 0x10 || family > 0x16) return null;
            string name = CpuName();
            int logical = Math.Max(Environment.ProcessorCount, 1);
            bool smt = logical % 2 == 0 && logical > 1;
            int phys = smt ? logical / 2 : logical;
            var s = new AmdLegacyCpuSensors(low, name, family, model, logical, phys, smt);
            s.BuildTopology();
            return s;
        }
        catch
        {
            return null;
        }
    }

    private static string CpuName()
    {
        string raw = (PawnIo.RegString("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", "ProcessorNameString") ?? "").Trim();
        if (raw.Length == 0) return "CPU";
        string n = raw;
        int idx = n.IndexOf(" Processor", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) n = n.Substring(0, idx);
        return n.Trim();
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
        uint len = 0;
        GetLogicalProcessorInformationEx(0, null, ref len);
        if (len == 0) return;
        byte[] buf = new byte[len];
        if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return;
        int n = Math.Min((int)len, buf.Length);
        int off = 0;
        int coreIdx = 0;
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
                        if (b < _logical)
                        {
                            _cpuCore[b] = coreIdx;
                            _cpuThread[b] = thread;
                            thread++;
                        }
                    }
                    if (first >= 0 && first < _logical && coreIdx < _coreLogical.Length) _coreLogical[coreIdx] = first;
                    coreIdx++;
                }
            }
            off += sz;
        }
    }

    public void Read(Sink sink)
    {
        try
        {
            double t = Now();
            if (t - _lastCpuSample >= 0.1)
            {
                _lastCpuSample = t;
                SampleUsage();
            }
            if (t - _lastMsrSample >= 0.25)
            {
                _lastMsrSample = t;
                SampleMsrs();
            }
            EmitUsage(sink);
            EmitTemperature(sink);
            EmitClocks(sink);
            EmitCStates(sink);
        }
        catch
        {
            // never throw out of Read
        }
    }

    private void SampleUsage()
    {
        int size = 48 * _logical;
        byte[] buf = new byte[size];
        int rc = NtQuerySystemInformation(8, buf, (uint)size, out _);
        if (rc != 0) return;
        for (int i = 0; i < _logical; i++)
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

    private void SampleMsrs()
    {
        uint? pll = _family == 0x14 ? _low.ReadAmd10MiscCtl(0, MISCCTL_CLOCK_POWER_TIMING_CTL_0) : null;
        int cores = Math.Min(_phys, _coreLogical.Length);
        for (int c = 0; c < cores; c++)
        {
            ulong? msr = _low.ReadAmd10Msr(unchecked((uint)_coreLogical[c]), MSR_K10_COFVID_STATUS);
            if (!msr.HasValue) continue;
            uint eax = unchecked((uint)msr.Value);
            double? mult = DecodeMultiplier(eax, pll);
            if (mult.HasValue)
            {
                double mhz = mult.Value * _refClockMhz;
                if (mhz >= 200.0 && mhz <= 8000.0) _coreClock[c] = mhz;
            }
            uint vid60 = (eax >> 9) & 0x7F;
            double v;
            if (_isSvi2)
            {
                uint vid = ((eax >> 13) & 0x80) | vid60;
                v = vid < 0xF8 ? 1.550 - 0.00625 * vid : 0.0;
            }
            else
            {
                v = vid60 < 0x7C ? 1.550 - 0.0125 * vid60 : 0.0;
            }
            if (v > 0.2 && v < 2.0) _coreVolt[c] = v;
        }
    }

    private double? DecodeMultiplier(uint eax, uint? pll)
    {
        switch (_family)
        {
            case 0x10:
            case 0x15:
            case 0x16:
                {
                    uint did = (eax >> 6) & 7;
                    uint fid = eax & 0x3F;
                    if (did > 4 || (_family == 0x10 && fid > 0x2F)) return null;
                    return 0.5 * (fid + 0x10) / (1 << (int)did);
                }
            case 0x11:
                {
                    uint did = (eax >> 6) & 7;
                    if (did > 3) return null;
                    return 0.5 * ((eax & 0x3F) + 0x08) / (1 << (int)did);
                }
            case 0x12:
                {
                    uint fid = (eax >> 4) & 0x1F;
                    double? div = (eax & 0xF) switch
                    {
                        0 => 1, 1 => 1.5, 2 => 2, 3 => 3, 4 => 4, 5 => 6, 6 => 8, 7 => 12, 8 => 16, _ => null,
                    };
                    return div.HasValue ? (fid + 0x10) / div.Value : null;
                }
            case 0x14:
                {
                    uint integral = (eax >> 4) & 0x1F;
                    uint fractional = eax & 0xF;
                    if (integral > 0x19 || fractional > 3 || !pll.HasValue) return null;
                    if (integral >= 15) fractional &= 0b10;
                    return ((pll.Value & 0x1F) + 0x10) / (integral + fractional * 0.25 + 1);
                }
            default:
                return null;
        }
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

    private void EmitTemperature(Sink sink)
    {
        uint? value = null;
        if (_hasSmuTemperature)
        {
            value = _low.ReadAmd10Smu(SMU_REPORTED_TEMP_CTRL_OFFSET);
            if (value.HasValue && (value.Value & 0x30000) != 0) return;
        }
        else
        {
            value = _low.ReadAmd10MiscCtl(0, MISCCTL_REPORTED_TEMPERATURE_CTL);
        }
        if (!value.HasValue) return;
        uint raw = value.Value >> 21;
        bool hasOffset = (_family == 0x15 || _family == 0x16) && (value.Value & 0x30000) == 0x30000;
        if (hasOffset && _family == 0x15 && _model <= 0x0F) raw &= 0x7FC;
        double temp = raw / 8.0 - (hasOffset ? 49.0 : 0.0);
        if (temp > 0.0 && temp < 125.0)
        {
            _packageTemp = temp;
            sink.Add(_enhancedGroup, "CPU (Tctl/Tdie)", "\u00B0C", temp);
        }
    }

    private void EmitClocks(Sink sink)
    {
        int cores = Math.Min(_phys, _coreClock.Length);
        double maxClock = 0.0;
        double maxVolt = 0.0;
        for (int c = 0; c < cores; c++)
        {
            if (_coreClock[c] > 0.0)
            {
                sink.Add(_cpuGroup, FormattableString.Invariant($"Core {c} Clock"), "MHz", _coreClock[c]);
                if (_coreClock[c] > maxClock) maxClock = _coreClock[c];
            }
            if (_coreVolt[c] > maxVolt) maxVolt = _coreVolt[c];
        }
        sink.Add(_cpuGroup, "Bus Clock", "MHz", _refClockMhz);
        if (maxClock > 0.0) sink.Add(_enhancedGroup, "CPU Max Clock", "MHz", maxClock);
        if (maxVolt > 0.0) sink.Add(_enhancedGroup, "CPU Core Voltage", "V", maxVolt);
    }

    private void EmitCStates(Sink sink)
    {
        var cs = _low.ReadAmd10CstateResidency();
        if (!cs.HasValue) return;
        sink.Add(_enhancedGroup, "CPU C0 Residency", "%", cs.Value.C0 / 256.0 * 100.0);
        sink.Add(_enhancedGroup, "CPU C1 Residency", "%", cs.Value.C1 / 256.0 * 100.0);
    }
}
