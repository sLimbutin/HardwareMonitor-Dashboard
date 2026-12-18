// Intel CPU sensors through the signed PawnIO IntelMSR module:
// package/core temperatures, RAPL power, power limits, clocks, voltage and usage.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace HardwareMonitor.Bridge;

public sealed class IntelCpuSensors
{
    private const uint MSR_PLATFORM_INFO = 0x000000CE;
    private const uint MSR_IA32_MPERF = 0x000000E7;
    private const uint MSR_IA32_APERF = 0x000000E8;
    private const uint MSR_IA32_PERF_STATUS = 0x00000198;
    private const uint MSR_IA32_THERM_STATUS = 0x0000019C;
    private const uint MSR_IA32_TEMPERATURE_TARGET = 0x000001A2;
    private const uint MSR_TURBO_RATIO_LIMIT = 0x000001AD;
    private const uint MSR_IA32_PACKAGE_THERM_STATUS = 0x000001B1;
    private const uint MSR_RAPL_POWER_UNIT = 0x00000606;
    private const uint MSR_PKG_POWER_LIMIT = 0x00000610;
    private const uint MSR_PKG_ENERGY_STATUS = 0x00000611;
    private const uint MSR_PKG_POWER_INFO = 0x00000614;
    private const uint MSR_DRAM_ENERGY_STATUS = 0x00000619;
    private const uint MSR_PP0_ENERGY_STATUS = 0x00000639;
    private const uint MSR_PP1_ENERGY_STATUS = 0x00000641;
    private const uint MSR_PLATFORM_ENERGY_STATUS = 0x0000064D;

    private static readonly uint[] ENERGY_MSRS =
    {
        MSR_PKG_ENERGY_STATUS, MSR_PP0_ENERGY_STATUS, MSR_PP1_ENERGY_STATUS,
        MSR_DRAM_ENERGY_STATUS, MSR_PLATFORM_ENERGY_STATUS,
    };

    private static readonly string[] ENERGY_LABELS =
    {
        "CPU Package Power", "CPU Cores Power", "CPU Graphics Power",
        "CPU Memory Power", "CPU Platform Power",
    };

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
    private readonly int _logical;
    private readonly int _phys;
    private readonly bool _smt;
    private readonly int[] _coreLogical;
    private readonly int[] _cpuCore;
    private readonly int[] _cpuThread;
    private readonly long[] _prevIdle;
    private readonly long[] _prevTotal;
    private readonly double[] _usage;
    private readonly ulong[] _prevAperf;
    private readonly ulong[] _prevMperf;
    private readonly double[] _effClock;
    private readonly double[] _coreClock;
    private readonly double[] _coreVolt;
    private readonly double[] _coreTemp;
    private readonly double[] _prevEnergy = new double[5];
    private readonly double[] _prevEnergyTime = new double[5];
    private readonly double[] _power = new double[5];
    private readonly bool[] _hasEnergy = new bool[5];
    private readonly double _energyUnit;
    private readonly double _powerUnit;
    private readonly double _tjMax;
    private readonly double _pl1;
    private readonly double _pl2;
    private readonly double _tdp;
    private readonly double _maxTurboRatio;
    private readonly bool _hasPackageTherm;
    private readonly bool _hasCoreTherm;
    private readonly bool _hasAperf;
    private double _lastCpuSample = -100.0;
    private double _lastMsrSample = -100.0;
    private double _packageTemp;

    private IntelCpuSensors(LowLevel low, string name, int logical, int phys, bool smt)
    {
        _low = low;
        _cpuGroup = $"CPU [#0]: {name}";
        _enhancedGroup = $"CPU [#0]: {name}: Enhanced";
        _logical = logical;
        _phys = phys;
        _smt = smt;
        _coreLogical = new int[Math.Max(phys, 1)];
        _cpuCore = new int[logical];
        _cpuThread = new int[logical];
        _prevIdle = new long[logical];
        _prevTotal = new long[logical];
        _usage = new double[logical];
        _prevAperf = new ulong[logical];
        _prevMperf = new ulong[logical];
        _effClock = new double[logical];
        _coreClock = new double[Math.Max(phys, 1)];
        _coreVolt = new double[Math.Max(phys, 1)];
        _coreTemp = new double[Math.Max(phys, 1)];

        ulong? target = low.ReadMsr(0, MSR_IA32_TEMPERATURE_TARGET);
        double tj = target.HasValue ? (double)((target.Value >> 16) & 0xFF) : 100.0;
        _tjMax = tj >= 50.0 && tj <= 125.0 ? tj : 100.0;
        _hasPackageTherm = low.ReadMsr(0, MSR_IA32_PACKAGE_THERM_STATUS).HasValue;
        _hasCoreTherm = low.ReadMsr(0, MSR_IA32_THERM_STATUS).HasValue;
        _hasAperf = low.ReadMsr(0, MSR_IA32_APERF).HasValue && low.ReadMsr(0, MSR_IA32_MPERF).HasValue;

        ulong? unit = low.ReadMsr(0, MSR_RAPL_POWER_UNIT);
        if (unit.HasValue)
        {
            int eu = (int)((unit.Value >> 8) & 0x1F);
            int pu = (int)(unit.Value & 0x0F);
            _energyUnit = eu <= 31 ? 1.0 / (1UL << eu) : 0.0;
            _powerUnit = pu <= 31 ? 1.0 / (1UL << pu) : 0.0;
        }

        ulong? limit = low.ReadMsr(0, MSR_PKG_POWER_LIMIT);
        if (limit.HasValue && _powerUnit > 0.0)
        {
            double p1 = (limit.Value & 0x7FFF) * _powerUnit;
            double p2 = ((limit.Value >> 32) & 0x7FFF) * _powerUnit;
            if (p1 >= 1.0 && p1 <= 1000.0) _pl1 = p1;
            if (p2 >= 1.0 && p2 <= 1000.0) _pl2 = p2;
        }
        ulong? info = low.ReadMsr(0, MSR_PKG_POWER_INFO);
        if (info.HasValue && _powerUnit > 0.0)
        {
            double tdp = (info.Value & 0x7FFF) * _powerUnit;
            if (tdp >= 1.0 && tdp <= 1000.0) _tdp = tdp;
        }
        ulong? turbo = low.ReadMsr(0, MSR_TURBO_RATIO_LIMIT);
        if (turbo.HasValue)
        {
            double ratio = turbo.Value & 0xFF;
            if (ratio >= 4.0 && ratio <= 100.0) _maxTurboRatio = ratio;
        }

        for (int i = 0; i < ENERGY_MSRS.Length; i++)
        {
            ulong? en = low.ReadMsr(0, ENERGY_MSRS[i]);
            if (en.HasValue && _energyUnit > 0.0)
            {
                _prevEnergy[i] = unchecked((uint)en.Value);
                _prevEnergyTime[i] = Now();
                _hasEnergy[i] = true;
            }
        }
    }

    public double PackageTemp => _packageTemp;

    public static IntelCpuSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasIntel) return null;
            string name = CpuName();
            int logical = Math.Max(Environment.ProcessorCount, 1);
            bool smt = logical % 2 == 0 && logical > 1;
            int phys = smt ? logical / 2 : logical;
            var s = new IntelCpuSensors(low, name, logical, phys, smt);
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
        int idx = n.IndexOf(" CPU", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) n = n.Substring(0, idx);
        idx = n.IndexOf(" Processor", StringComparison.OrdinalIgnoreCase);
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
            EmitClocks(sink);
            EmitTemps(sink);
            EmitPower(sink);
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
        double t = Now();
        if (_hasAperf)
        {
            for (int i = 0; i < _logical; i++)
            {
                ulong? ap = _low.ReadMsr((uint)i, MSR_IA32_APERF);
                if (!ap.HasValue) continue;
                ulong? mp = _low.ReadMsr((uint)i, MSR_IA32_MPERF);
                if (!mp.HasValue) continue;
                if (_prevMperf[i] != 0 && mp.Value > _prevMperf[i] && ap.Value >= _prevAperf[i])
                {
                    double ratio = (ap.Value - _prevAperf[i]) / (double)(mp.Value - _prevMperf[i]);
                    double mhz = ratio * 100.0;
                    if (mhz >= 100.0 && mhz <= 8000.0) _effClock[i] = mhz;
                }
                _prevAperf[i] = ap.Value;
                _prevMperf[i] = mp.Value;
            }
        }

        int cores = Math.Min(_phys, _coreLogical.Length);
        for (int c = 0; c < cores; c++)
        {
            uint lp = unchecked((uint)_coreLogical[c]);
            ulong? ps = _low.ReadMsr(lp, MSR_IA32_PERF_STATUS);
            if (ps.HasValue)
            {
                double ratio = (ps.Value >> 8) & 0xFF;
                if (ratio >= 4.0 && ratio <= 100.0) _coreClock[c] = ratio * 100.0;
                uint vid = (uint)((ps.Value >> 32) & 0xFFFF);
                if (vid == 0) vid = (uint)(ps.Value & 0xFFFF);
                if (vid > 0)
                {
                    double v = vid / 8192.0;
                    if (v > 0.2 && v < 2.5) _coreVolt[c] = v;
                }
            }
            if (_hasCoreTherm)
            {
                ulong? th = _low.ReadMsr(lp, MSR_IA32_THERM_STATUS);
                if (th.HasValue && (th.Value & 0x8000_0000UL) != 0)
                {
                    double delta = (th.Value >> 16) & 0x7F;
                    double temp = _tjMax - delta;
                    if (temp > 1.0 && temp < 125.0) _coreTemp[c] = temp;
                }
            }
        }

        for (int i = 0; i < ENERGY_MSRS.Length; i++)
        {
            if (!_hasEnergy[i]) continue;
            ulong? en = _low.ReadMsr(0, ENERGY_MSRS[i]);
            if (!en.HasValue) continue;
            double cur = unchecked((uint)en.Value);
            double dt = t - _prevEnergyTime[i];
            if (dt >= 0.1)
            {
                double delta = cur >= _prevEnergy[i] ? cur - _prevEnergy[i] : (4294967296.0 - _prevEnergy[i]) + cur;
                double w = delta * _energyUnit / dt;
                if (w >= 0.0 && w < 2000.0) _power[i] = w;
                _prevEnergy[i] = cur;
                _prevEnergyTime[i] = t;
            }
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

    private void EmitClocks(Sink sink)
    {
        int cores = Math.Min(_phys, _coreClock.Length);
        double maxClock = 0.0;
        for (int c = 0; c < cores; c++)
        {
            if (_coreClock[c] > 0.0)
            {
                sink.Add(_cpuGroup, FormattableString.Invariant($"Core {c} Clock"), "MHz", _coreClock[c]);
                if (_coreClock[c] > maxClock) maxClock = _coreClock[c];
            }
            if (_coreVolt[c] > 0.0)
            {
                sink.Add(_cpuGroup, FormattableString.Invariant($"Core {c} VID"), "V", _coreVolt[c]);
            }
        }
        sink.Add(_cpuGroup, "Bus Clock", "MHz", 100.0);
        if (maxClock > 0.0) sink.Add(_enhancedGroup, "CPU Max Clock", "MHz", maxClock);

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
        sink.Add(_cpuGroup, "Average Effective Clock", "MHz", cnt > 0 ? sum / cnt : 0.0);
    }

    private void EmitTemps(Sink sink)
    {
        if (_hasPackageTherm)
        {
            ulong? th = _low.ReadMsr(0, MSR_IA32_PACKAGE_THERM_STATUS);
            if (th.HasValue && (th.Value & 0x8000_0000UL) != 0)
            {
                double delta = (th.Value >> 16) & 0x7F;
                double temp = _tjMax - delta;
                if (temp > 1.0 && temp < 125.0)
                {
                    _packageTemp = temp;
                    sink.Add(_enhancedGroup, "CPU Package", "\u00B0C", temp);
                }
            }
        }
        int cores = Math.Min(_phys, _coreTemp.Length);
        for (int c = 0; c < cores; c++)
        {
            if (_coreTemp[c] > 0.0)
            {
                sink.Add(_enhancedGroup, FormattableString.Invariant($"CPU Core #{c + 1}"), "\u00B0C", _coreTemp[c]);
            }
        }
        sink.Add(_enhancedGroup, "CPU TjMax", "\u00B0C", _tjMax);
    }

    private void EmitPower(Sink sink)
    {
        for (int i = 0; i < ENERGY_MSRS.Length; i++)
        {
            if (_hasEnergy[i] && _power[i] > 0.0)
            {
                sink.Add(_enhancedGroup, ENERGY_LABELS[i], "W", _power[i]);
            }
        }
        if (_pl1 > 0.0) sink.Add(_enhancedGroup, "CPU Package Power Limit (PL1)", "W", _pl1);
        if (_pl2 > 0.0) sink.Add(_enhancedGroup, "CPU Package Power Limit (PL2)", "W", _pl2);
        if (_tdp > 0.0) sink.Add(_enhancedGroup, "CPU TDP", "W", _tdp);
        if (_maxTurboRatio > 0.0)
        {
            sink.Add(_enhancedGroup, "CPU Max Turbo Ratio", "x", _maxTurboRatio);
            sink.Add(_enhancedGroup, "CPU Max Turbo Clock", "MHz", _maxTurboRatio * 100.0);
        }
        ulong? ps = _low.ReadMsr(0, MSR_IA32_PERF_STATUS);
        if (ps.HasValue)
        {
            uint vid = (uint)((ps.Value >> 32) & 0xFFFF);
            if (vid > 0)
            {
                double v = vid / 8192.0;
                if (v > 0.2 && v < 2.5) sink.Add(_enhancedGroup, "CPU Core Voltage", "V", v);
            }
        }
    }
}
