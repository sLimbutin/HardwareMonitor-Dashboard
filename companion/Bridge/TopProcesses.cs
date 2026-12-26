// Top 5 processes by CPU, RAM, GPU usage and resident per-process VRAM.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HardwareMonitor.Bridge;

public sealed unsafe class TopProcessReader
{
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;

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

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetProcessHeap();

    [DllImport("kernel32.dll")]
    private static extern IntPtr HeapAlloc(IntPtr heap, uint flags, nuint bytes);

    [DllImport("kernel32.dll")]
    private static extern int HeapFree(IntPtr heap, uint flags, IntPtr mem);

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhItem
    {
        public ushort* Name;
        public uint Status;
        public double Value;
    }

    private sealed class ProcSample
    {
        public int Pid;
        public string Name = "";
        public double CpuPct;
        public double MemMb;
    }

    private readonly Dictionary<int, double> _prevCpu = new();
    private DateTime _lastSampleUtc = DateTime.MinValue;
    private IntPtr _gpuQuery;
    private IntPtr _gpuCounter;
    private bool _gpuPdhReady;
    private IntPtr _vramCounter;
    private bool _vramPdhReady;
    private readonly bool _filterGpu;
    private readonly string _gpuPrefix = "";

    public TopProcessReader(bool filterGpu = false, uint luidHigh = 0, uint luidLow = 0)
    {
        _filterGpu = filterGpu;
        _gpuPrefix = filterGpu ? $"luid_0x{luidHigh:X8}_0x{luidLow:X8}_" : "";
        InitGpuPdh();
    }

    private void InitGpuPdh()
    {
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out IntPtr query) != 0 || query == IntPtr.Zero) return;
            uint st = PdhAddEnglishCounterW(query, "\\GPU Engine(*)\\Utilization Percentage", IntPtr.Zero, out IntPtr counter);
            if (st != 0) st = PdhAddCounterW(query, "\\GPU Engine(*)\\Utilization Percentage", IntPtr.Zero, out counter);
            if (st == 0 && counter != IntPtr.Zero)
            {
                _gpuCounter = counter;
                _gpuPdhReady = true;
            }
            // Local Usage is the resident per-process VRAM that adds up to the adapter total.
            // Dedicated Usage can report inflated values on affected Windows/driver builds.
            uint vst = PdhAddEnglishCounterW(query, "\\GPU Process Memory(*)\\Local Usage", IntPtr.Zero, out IntPtr vramCounter);
            if (vst != 0) vst = PdhAddCounterW(query, "\\GPU Process Memory(*)\\Local Usage", IntPtr.Zero, out vramCounter);
            if (vst != 0) vst = PdhAddEnglishCounterW(query, "\\GPU Process Memory(*)\\Dedicated Usage", IntPtr.Zero, out vramCounter);
            if (vst != 0) vst = PdhAddCounterW(query, "\\GPU Process Memory(*)\\Dedicated Usage", IntPtr.Zero, out vramCounter);
            if (vst == 0 && vramCounter != IntPtr.Zero)
            {
                _vramCounter = vramCounter;
                _vramPdhReady = true;
            }
            if (!_gpuPdhReady && !_vramPdhReady)
            {
                PdhCloseQuery(query);
                return;
            }
            _gpuQuery = query;
            PdhCollectQueryData(_gpuQuery);
        }
        catch
        {
            // GPU process stats are optional.
        }
    }

    public TopProcessSnapshot Read()
    {
        var result = new TopProcessSnapshot();
        try
        {
            DateTime now = DateTime.UtcNow;
            double wall = _lastSampleUtc == DateTime.MinValue ? 0.0 : (now - _lastSampleUtc).TotalSeconds;
            _lastSampleUtc = now;
            int cores = Math.Max(Environment.ProcessorCount, 1);

            var samples = new List<ProcSample>();
            var pidNames = new Dictionary<int, string>();
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { all = Array.Empty<Process>(); }

            foreach (Process p in all)
            {
                try
                {
                    int pid = p.Id;
                    string name = (p.ProcessName ?? "").Trim();
                    if (pid <= 0 || name.Length == 0 || name.Equals("Idle", StringComparison.OrdinalIgnoreCase)) continue;
                    pidNames[pid] = name;

                    double cpuSec = 0.0;
                    try { cpuSec = p.TotalProcessorTime.TotalSeconds; } catch { }
                    double cpuPct = 0.0;
                    if (wall > 0.2 && _prevCpu.TryGetValue(pid, out double prev))
                    {
                        double delta = cpuSec - prev;
                        if (delta > 0.0) cpuPct = delta / wall / cores * 100.0;
                    }
                    _prevCpu[pid] = cpuSec;

                    double memMb = 0.0;
                    try { memMb = p.WorkingSet64 / 1048576.0; } catch { }

                    samples.Add(new ProcSample { Pid = pid, Name = name, CpuPct = cpuPct, MemMb = memMb });
                }
                catch
                {
                    // Process exited or access denied.
                }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            // Drop CPU history for processes that no longer exist.
            var activePids = new HashSet<int>(pidNames.Keys);
            var stale = new List<int>();
            foreach (int pid in _prevCpu.Keys) if (!activePids.Contains(pid)) stale.Add(pid);
            foreach (int pid in stale) _prevCpu.Remove(pid);

            var cpu = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var ram = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (ProcSample s in samples)
            {
                cpu[s.Name] = (cpu.TryGetValue(s.Name, out double c) ? c : 0.0) + s.CpuPct;
                ram[s.Name] = (ram.TryGetValue(s.Name, out double r) ? r : 0.0) + s.MemMb;
            }
            result.Cpu = Top5(cpu, 0.0);
            result.Ram = Top5(ram, 0.0);

            if ((_gpuPdhReady || _vramPdhReady) && PdhCollectQueryData(_gpuQuery) == 0)
            {
                if (_gpuPdhReady)
                {
                    List<(string Name, double Value)> rows = ReadCounterArray(_gpuCounter);
                    if (rows != null)
                    {
                        var gpuByPid = new Dictionary<int, double>();
                        foreach (var (instance, raw) in rows)
                        {
                            if (_filterGpu && instance.IndexOf(_gpuPrefix, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            int pid = ParsePid(instance);
                            if (pid <= 0) continue;
                            double v = Math.Clamp(raw, 0.0, 100.0);
                            if (v <= 0.01) continue;
                            gpuByPid[pid] = (gpuByPid.TryGetValue(pid, out double cur) ? cur : 0.0) + v;
                        }
                        var gpuByName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        foreach (var kv in gpuByPid)
                        {
                            if (!pidNames.TryGetValue(kv.Key, out string name) || name.Length == 0) continue;
                            double v = Math.Min(kv.Value, 100.0);
                            gpuByName[name] = (gpuByName.TryGetValue(name, out double cur) ? cur : 0.0) + v;
                        }
                        var gpuList = Top5(gpuByName, 0.01);
                        foreach (TopProcessItem item in gpuList) item.Value = Math.Min(item.Value, 100.0);
                        result.Gpu = gpuList;
                    }
                }
                if (_vramPdhReady)
                {
                    List<(string Name, double Value)> rows = ReadCounterArray(_vramCounter);
                    if (rows != null)
                    {
                        var vramByPid = new Dictionary<int, double>();
                        foreach (var (instance, raw) in rows)
                        {
                            if (_filterGpu && instance.IndexOf(_gpuPrefix, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            int pid = ParsePid(instance);
                            if (pid <= 0) continue;
                            if (raw <= 0.0) continue;
                            vramByPid[pid] = (vramByPid.TryGetValue(pid, out double cur) ? cur : 0.0) + raw;
                        }
                        var vramByName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        foreach (var kv in vramByPid)
                        {
                            if (!pidNames.TryGetValue(kv.Key, out string name) || name.Length == 0) continue;
                            double mb = kv.Value / 1048576.0;
                            if (mb <= 0.0) continue;
                            vramByName[name] = (vramByName.TryGetValue(name, out double cur) ? cur : 0.0) + mb;
                        }
                        result.Vram = Top5(vramByName, 0.0);
                    }
                }
            }
        }
        catch
        {
            // Never fail the sensor loop because process data is unavailable.
        }
        return result;
    }

    private static List<TopProcessItem> Top5(Dictionary<string, double> values, double minValue)
    {
        return values
            .Where(kv => kv.Value > minValue)
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .Select(kv => new TopProcessItem { Name = kv.Key, Value = kv.Value })
            .ToList();
    }

    private static int ParsePid(string instance)
    {
        if (string.IsNullOrEmpty(instance)) return 0;
        int i = instance.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return 0;
        i += 4;
        int start = i;
        while (i < instance.Length && char.IsAsciiDigit(instance[i])) i++;
        if (i == start) return 0;
        return int.TryParse(instance.AsSpan(start, i - start), out int pid) ? pid : 0;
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
}
