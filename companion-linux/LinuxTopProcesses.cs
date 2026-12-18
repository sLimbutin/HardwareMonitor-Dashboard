// Linux top processes: reads /proc/<pid> CPU and memory usage and lists running process names.
using System.Globalization;

namespace HardwareMonitor.Bridge;

public sealed class LinuxTopProcessReader
{
    private readonly string _root;
    private readonly Dictionary<int, long> _prevTicks = new();
    private long _prevSampleMs;

    public LinuxTopProcessReader(string root = "/")
    {
        _root = string.IsNullOrWhiteSpace(root) ? "/" : root;
    }

    private string ProcRoot => Path.Combine(_root, "proc");

    public TopProcessSnapshot Read()
    {
        var result = new TopProcessSnapshot();
        try
        {
            long now = Environment.TickCount64;
            double dt = _prevSampleMs == 0 ? 0.0 : (now - _prevSampleMs) / 1000.0;
            _prevSampleMs = now;
            int cores = Math.Max(Environment.ProcessorCount, 1);
            int pageSize = Math.Max(Environment.SystemPageSize, 1024);
            int selfPid = Environment.ProcessId;

            var samples = new List<(string Name, double CpuPct, double MemMb)>();
            var currentTicks = new Dictionary<int, long>();

            foreach (string dir in SafeDirs(ProcRoot))
            {
                string pidText = Path.GetFileName(dir);
                if (!int.TryParse(pidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)) continue;
                if (pid == selfPid) continue;
                try
                {
                    string stat = ReadFile(Path.Combine(dir, "stat"));
                    if (string.IsNullOrEmpty(stat)) continue;
                    int open = stat.IndexOf('(');
                    int close = stat.LastIndexOf(')');
                    if (open < 0 || close <= open) continue;
                    string name = stat.Substring(open + 1, close - open - 1).Trim();
                    if (name.Length == 0) continue;
                    string after = stat.Substring(close + 1).Trim();
                    string[] fields = after.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    // fields[0] = state (field 3). utime = field 14 -> index 11, stime = field 15 -> index 12.
                    if (fields.Length < 13) continue;
                    if (!long.TryParse(fields[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out long utime)) continue;
                    if (!long.TryParse(fields[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out long stime)) continue;
                    long ticks = utime + stime;
                    double cpuPct = 0.0;
                    if (dt > 0.2 && _prevTicks.TryGetValue(pid, out long prev) && ticks >= prev)
                    {
                        double dTicks = ticks - prev;
                        cpuPct = dTicks / 100.0 / dt / cores * 100.0;
                    }
                    currentTicks[pid] = ticks;

                    double memMb = 0.0;
                    string statm = ReadFile(Path.Combine(dir, "statm"));
                    if (!string.IsNullOrEmpty(statm))
                    {
                        string[] sp = statm.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (sp.Length >= 2 && long.TryParse(sp[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long pages) && pages > 0)
                            memMb = pages * (double)pageSize / 1048576.0;
                    }
                    samples.Add((name, Math.Max(0.0, cpuPct), memMb));
                }
                catch
                {
                    // Process exited or cannot be read.
                }
            }

            _prevTicks.Clear();
            foreach (var kv in currentTicks) _prevTicks[kv.Key] = kv.Value;

            var cpu = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var ram = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in samples)
            {
                cpu[s.Name] = (cpu.TryGetValue(s.Name, out double c) ? c : 0.0) + s.CpuPct;
                ram[s.Name] = (ram.TryGetValue(s.Name, out double r) ? r : 0.0) + s.MemMb;
            }
            result.Cpu = Top5(cpu, 0.0);
            result.Ram = Top5(ram, 0.0);
        }
        catch
        {
            // Never fail the sensor loop because process data is unavailable.
        }
        return result;
    }

    public List<string> RunningApps()
    {
        var apps = new List<string>();
        try
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int selfPid = Environment.ProcessId;
            foreach (string dir in SafeDirs(ProcRoot))
            {
                string pidText = Path.GetFileName(dir);
                if (!int.TryParse(pidText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)) continue;
                if (pid == selfPid) continue;
                string comm = (ReadFile(Path.Combine(dir, "comm")) ?? "").Trim();
                if (comm.Length <= 1) continue;
                if (comm.Equals("HardwareMonitorCompanion", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(comm)) apps.Add(comm);
                if (apps.Count >= 120) break;
            }
        }
        catch { }
        apps.Sort(StringComparer.OrdinalIgnoreCase);
        return apps;
    }

    private static List<string> SafeDirs(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return new List<string>();
            var list = new List<string>(Directory.GetDirectories(path));
            list.Sort(StringComparer.Ordinal);
            return list;
        }
        catch { return new List<string>(); }
    }

    private static string ReadFile(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch { return null; }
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
}
