// Linux sensor reader: reads CPU, memory, GPU, storage, network, hwmon, thermal and battery data from /proc and /sys.
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HardwareMonitor.Bridge;

public sealed class LinuxSensorReader
{
    private readonly string _root;
    private bool _hasCpuPrev;
    private long _prevCpuTotal;
    private long _prevCpuIdle;
    private bool _hasNetPrev;
    private readonly Dictionary<string, (long Rx, long Tx)> _prevNet = new();
    private bool _hasDiskPrev;
    private long _prevDiskReadSectors;
    private long _prevDiskWriteSectors;
    private long _prevSampleMs;
    private bool? _nvidiaAvailable;
    private long _lastNvidiaMs;

    public LinuxSensorReader(string root = "/")
    {
        _root = string.IsNullOrWhiteSpace(root) ? "/" : root;
    }

    private string PathOf(string relative)
    {
        if (relative.StartsWith("/", StringComparison.Ordinal)) relative = relative.TrimStart('/');
        return Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private static string ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch { return null; }
    }

    private static double? ReadNumber(string path)
    {
        string text = ReadText(path);
        if (text == null) return null;
        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return v;
        return null;
    }

    private static long? ReadLong(string path)
    {
        string text = ReadText(path);
        if (text == null) return null;
        if (long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)) return v;
        return null;
    }

    private static bool IsCpuChip(string name)
    {
        string n = (name ?? "").ToLowerInvariant();
        return n.Contains("k10temp") || n.Contains("coretemp") || n.Contains("zenpower") ||
               n.Contains("cpu_thermal") || n.Contains("soc_thermal") || n.Contains("x86_pkg_temp") ||
               n.Contains("cpu-thermal") || n.Contains("acpitz");
    }

    private static bool IsGpuChip(string name)
    {
        string n = (name ?? "").ToLowerInvariant();
        return n.Contains("amdgpu") || n.Contains("radeon") || n.Contains("nouveau") ||
               n.Contains("nvidia") || n.Contains("i915") || n.Contains("xe");
    }

    private static int FileIndex(string path, string prefix)
    {
        string file = Path.GetFileName(path);
        if (!file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return int.MaxValue;
        string rest = file.Substring(prefix.Length);
        int cut = rest.IndexOf('_');
        if (cut >= 0) rest = rest.Substring(0, cut);
        return int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ? idx : int.MaxValue;
    }

    private static List<string> SortedFiles(string dir, string pattern)
    {
        try
        {
            var list = new List<string>(Directory.GetFiles(dir, pattern));
            list.Sort((a, b) =>
            {
                int ia = FileIndex(a, pattern.Substring(0, pattern.IndexOf('*')));
                int ib = FileIndex(b, pattern.Substring(0, pattern.IndexOf('*')));
                return ia != ib ? ia.CompareTo(ib) : string.CompareOrdinal(a, b);
            });
            return list;
        }
        catch { return new List<string>(); }
    }

    private static List<string> SortedDirs(string dir, string pattern)
    {
        try
        {
            var list = new List<string>(Directory.GetDirectories(dir, pattern));
            list.Sort(StringComparer.Ordinal);
            return list;
        }
        catch { return new List<string>(); }
    }

    private static double Round2(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public void Read(Sink sink)
    {
        long nowMs = Environment.TickCount64;
        double dt = _prevSampleMs == 0 ? 0.0 : (nowMs - _prevSampleMs) / 1000.0;
        _prevSampleMs = nowMs;
        if (dt <= 0.05) dt = 1.0;

        ReadCpu(sink);
        ReadMemory(sink);
        ReadSystem(sink);
        ReadNetwork(sink, dt);
        ReadDiskRates(sink, dt);

        bool cpuTempAdded = false;
        bool gpuTempAdded = false;
        bool moboTempAdded = false;
        ReadHwmon(sink, ref cpuTempAdded, ref gpuTempAdded, ref moboTempAdded);

        bool gpuUsageAdded = false;
        bool gpuMemAdded = false;
        ReadGpuSysfs(sink, ref gpuUsageAdded, ref gpuTempAdded, ref gpuMemAdded);
        ReadThermalZones(sink, ref cpuTempAdded, ref gpuTempAdded, ref moboTempAdded);
        ReadNvidia(sink, ref gpuUsageAdded, ref gpuTempAdded, ref gpuMemAdded);

        if (OperatingSystem.IsLinux() && IsRealRoot()) ReadDiskUsage(sink);
        ReadBattery(sink);
    }

    private bool IsRealRoot()
    {
        return string.IsNullOrEmpty(_root) || _root == "/" || _root == "\\";
    }

    // ── CPU ──────────────────────────────────────────────────────────────────

    private void ReadCpu(Sink sink)
    {
        try
        {
            string[] lines = (ReadText(PathOf("proc/stat")) ?? "").Split('\n');
            foreach (string line in lines)
            {
                if (!line.StartsWith("cpu ", StringComparison.Ordinal)) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5) break;
                long user = ParseLong(parts, 1);
                long nice = ParseLong(parts, 2);
                long system = ParseLong(parts, 3);
                long idle = ParseLong(parts, 4);
                long iowait = ParseLong(parts, 5);
                long irq = ParseLong(parts, 6);
                long softirq = ParseLong(parts, 7);
                long steal = ParseLong(parts, 8);
                long total = user + nice + system + idle + iowait + irq + softirq + steal;
                long idleAll = idle + iowait;
                double usage;
                if (_hasCpuPrev && total > _prevCpuTotal)
                {
                    long dTotal = total - _prevCpuTotal;
                    long dIdle = Math.Max(0, idleAll - _prevCpuIdle);
                    usage = 100.0 * (1.0 - (double)dIdle / dTotal);
                }
                else if (total > 0)
                {
                    usage = 100.0 * (1.0 - (double)idleAll / total);
                }
                else
                {
                    usage = 0.0;
                }
                usage = Math.Clamp(usage, 0.0, 100.0);
                _prevCpuTotal = total;
                _prevCpuIdle = idleAll;
                _hasCpuPrev = true;
                sink.Add("CPU", "CPU Usage", "%", Round2(usage));
                break;
            }
        }
        catch { }

        try
        {
            double? mhz = null;
            foreach (string rel in new[]
                     {
                         "sys/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq",
                         "sys/devices/system/cpu/cpu0/cpufreq/cpuinfo_cur_freq",
                     })
            {
                double? khz = ReadNumber(PathOf(rel));
                if (khz.HasValue && khz.Value > 0) { mhz = khz.Value / 1000.0; break; }
            }
            if (!mhz.HasValue)
            {
                string cpuinfo = ReadText(PathOf("proc/cpuinfo")) ?? "";
                foreach (string line in cpuinfo.Split('\n'))
                {
                    if (!line.StartsWith("cpu MHz", StringComparison.OrdinalIgnoreCase)) continue;
                    int colon = line.IndexOf(':');
                    if (colon < 0) continue;
                    if (double.TryParse(line.Substring(colon + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0)
                    {
                        mhz = v;
                        break;
                    }
                }
            }
            if (mhz.HasValue && mhz.Value > 0)
                sink.Add("CPU", "CPU Clock", "MHz", Math.Round(mhz.Value, 1, MidpointRounding.AwayFromZero));
        }
        catch { }
    }

    private static long ParseLong(string[] parts, int idx)
    {
        if (idx >= parts.Length) return 0;
        return long.TryParse(parts[idx], NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
    }

    // ── Memory ───────────────────────────────────────────────────────────────

    private void ReadMemory(Sink sink)
    {
        try
        {
            string text = ReadText(PathOf("proc/meminfo"));
            if (string.IsNullOrEmpty(text)) return;
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (string line in text.Split('\n'))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string key = line.Substring(0, colon).Trim();
                string rest = line.Substring(colon + 1).Trim();
                string[] parts = rest.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) values[key] = v; // kB
            }
            if (!values.TryGetValue("MemTotal", out double totalKb) || totalKb <= 0) return;
            double availKb;
            if (!values.TryGetValue("MemAvailable", out availKb))
            {
                availKb = 0;
                if (values.TryGetValue("MemFree", out double free)) availKb += free;
                if (values.TryGetValue("Buffers", out double buffers)) availKb += buffers;
                if (values.TryGetValue("Cached", out double cached)) availKb += cached;
            }
            double usedKb = Math.Max(0, totalKb - availKb);
            double usedGb = usedKb * 1024.0 / 1073741824.0;
            double freeGb = Math.Max(0, availKb) * 1024.0 / 1073741824.0;
            double pct = Math.Clamp(usedKb / totalKb * 100.0, 0.0, 100.0);
            sink.Add("Memory", "Used Memory", "GB", Round2(usedGb));
            sink.Add("Memory", "Free Memory", "GB", Round2(freeGb));
            sink.Add("Memory", "Memory Usage", "%", Round2(pct));
            if (values.TryGetValue("SwapTotal", out double swapTotal) && values.TryGetValue("SwapFree", out double swapFree) && swapTotal > 0)
            {
                double swapUsedGb = Math.Max(0, swapTotal - swapFree) * 1024.0 / 1073741824.0;
                sink.Add("Memory", "Used Swap", "GB", Round2(swapUsedGb));
            }
        }
        catch { }
    }

    // ── System ───────────────────────────────────────────────────────────────

    private void ReadSystem(Sink sink)
    {
        try
        {
            string load = ReadText(PathOf("proc/loadavg"));
            if (!string.IsNullOrEmpty(load))
            {
                string[] parts = load.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double l1))
                    sink.Add("System", "Load Average", "", Math.Round(l1, 2, MidpointRounding.AwayFromZero));
            }
        }
        catch { }
        try
        {
            string up = ReadText(PathOf("proc/uptime"));
            if (!string.IsNullOrEmpty(up))
            {
                string[] parts = up.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) && sec >= 0)
                    sink.Add("System", "System Uptime", "h", Math.Round(sec / 3600.0, 2, MidpointRounding.AwayFromZero));
            }
        }
        catch { }
    }

    // ── Network ──────────────────────────────────────────────────────────────

    private void ReadNetwork(Sink sink, double dt)
    {
        try
        {
            string text = ReadText(PathOf("proc/net/dev"));
            if (string.IsNullOrEmpty(text)) return;
            var current = new Dictionary<string, (long Rx, long Tx)>(StringComparer.Ordinal);
            foreach (string raw in text.Split('\n'))
            {
                int colon = raw.IndexOf(':');
                if (colon <= 0) continue;
                string name = raw.Substring(0, colon).Trim();
                if (name.Length == 0 || name == "lo" || name.StartsWith("lo:", StringComparison.Ordinal)) continue;
                if (name.Contains('|')) continue; // header line
                string[] parts = raw.Substring(colon + 1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 16) continue;
                if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long rx)) continue;
                if (!long.TryParse(parts[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out long tx)) continue;
                current[name] = (rx, tx);
            }
            long sumRx = 0, sumTx = 0;
            foreach (var kv in current) { sumRx += kv.Value.Rx; sumTx += kv.Value.Tx; }
            double downKb = 0.0, upKb = 0.0;
            if (_hasNetPrev && dt > 0)
            {
                long prevRx = 0, prevTx = 0;
                foreach (var kv in _prevNet) { prevRx += kv.Value.Rx; prevTx += kv.Value.Tx; }
                long dRx = Math.Max(0, sumRx - prevRx);
                long dTx = Math.Max(0, sumTx - prevTx);
                downKb = dRx / dt / 1024.0;
                upKb = dTx / dt / 1024.0;
            }
            _prevNet.Clear();
            foreach (var kv in current) _prevNet[kv.Key] = kv.Value;
            _hasNetPrev = true;
            sink.Add("Network", "Network Download", "KB/s", Math.Round(downKb, 1, MidpointRounding.AwayFromZero));
            sink.Add("Network", "Network Upload", "KB/s", Math.Round(upKb, 1, MidpointRounding.AwayFromZero));
        }
        catch { }
    }

    // ── Storage ──────────────────────────────────────────────────────────────

    private static readonly Regex WholeDiskRegex = new("^(sd[a-z]+|hd[a-z]+|vd[a-z]+|xvd[a-z]+|nvme\\d+n\\d+|mmcblk\\d+|md\\d+|dm-\\d+)$", RegexOptions.Compiled);

    private void ReadDiskRates(Sink sink, double dt)
    {
        try
        {
            string text = ReadText(PathOf("proc/diskstats"));
            if (string.IsNullOrEmpty(text)) return;
            bool hasSysBlock = Directory.Exists(PathOf("sys/block"));
            long readSectors = 0, writeSectors = 0;
            bool any = false;
            foreach (string raw in text.Split('\n'))
            {
                string[] p = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 10) continue;
                string name = p[2];
                bool include;
                if (hasSysBlock) include = Directory.Exists(PathOf("sys/block/" + name));
                else include = WholeDiskRegex.IsMatch(name);
                if (!include) continue;
                if (!long.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out long rs)) continue;
                if (!long.TryParse(p[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ws)) continue;
                readSectors += rs;
                writeSectors += ws;
                any = true;
            }
            if (!any) return;
            double readKb = 0.0, writeKb = 0.0;
            if (_hasDiskPrev && dt > 0)
            {
                long dRead = Math.Max(0, readSectors - _prevDiskReadSectors);
                long dWrite = Math.Max(0, writeSectors - _prevDiskWriteSectors);
                readKb = dRead * 512.0 / dt / 1024.0;
                writeKb = dWrite * 512.0 / dt / 1024.0;
            }
            _prevDiskReadSectors = readSectors;
            _prevDiskWriteSectors = writeSectors;
            _hasDiskPrev = true;
            sink.Add("Storage", "Disk Read", "KB/s", Math.Round(readKb, 1, MidpointRounding.AwayFromZero));
            sink.Add("Storage", "Disk Write", "KB/s", Math.Round(writeKb, 1, MidpointRounding.AwayFromZero));
        }
        catch { }
    }

    private void ReadDiskUsage(Sink sink)
    {
        try
        {
            DriveInfo rootDrive = null;
            DriveInfo[] drives = DriveInfo.GetDrives();
            foreach (DriveInfo d in drives)
            {
                try
                {
                    if (d.Name == "/") { rootDrive = d; break; }
                }
                catch { }
            }
            if (rootDrive == null)
            {
                foreach (DriveInfo d in drives)
                {
                    try { if (d.IsReady) { rootDrive = d; break; } } catch { }
                }
            }
            if (rootDrive == null) return;
            double totalGb = rootDrive.TotalSize / 1073741824.0;
            double freeGb = rootDrive.AvailableFreeSpace / 1073741824.0;
            double usedGb = Math.Max(0, totalGb - freeGb);
            double pct = totalGb > 0 ? Math.Clamp(usedGb / totalGb * 100.0, 0.0, 100.0) : 0.0;
            sink.Add("Storage", "Disk Used", "GB", Round2(usedGb));
            sink.Add("Storage", "Disk Free", "GB", Round2(freeGb));
            sink.Add("Storage", "Disk Usage", "%", Round2(pct));
        }
        catch { }
    }

    // ── hwmon (temperatures, fans, power) ────────────────────────────────────

    private void ReadHwmon(Sink sink, ref bool cpuTempAdded, ref bool gpuTempAdded, ref bool moboTempAdded)
    {
        try
        {
            foreach (string dir in SortedDirs(PathOf("sys/class/hwmon"), "hwmon*"))
            {
                string chip = (ReadText(Path.Combine(dir, "name")) ?? "").Trim();
                string chipLower = chip.ToLowerInvariant();
                bool isCpu = IsCpuChip(chip);
                bool isGpu = IsGpuChip(chip);

                foreach (string tempInput in SortedFiles(dir, "temp*_input"))
                {
                    double? millis = ReadNumber(tempInput);
                    if (!millis.HasValue) continue;
                    double temp = millis.Value / 1000.0;
                    if (temp < -40.0 || temp > 150.0) continue;
                    string label = (ReadText(tempInput.Substring(0, tempInput.Length - "_input".Length) + "_label") ?? "").Trim();
                    if (isCpu)
                    {
                        if (!cpuTempAdded)
                        {
                            sink.Add("CPU", "CPU Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                            cpuTempAdded = true;
                        }
                    }
                    else if (isGpu)
                    {
                        if (!gpuTempAdded)
                        {
                            sink.Add("GPU", "GPU Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                            gpuTempAdded = true;
                        }
                    }
                    else
                    {
                        if (!moboTempAdded)
                        {
                            sink.Add("Motherboard", "Motherboard Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                            moboTempAdded = true;
                        }
                    }
                }

                bool cpuFanAdded = false, gpuFanAdded = false, sysFanAdded = false;
                foreach (string fanInput in SortedFiles(dir, "fan*_input"))
                {
                    double? rpm = ReadNumber(fanInput);
                    if (!rpm.HasValue || rpm.Value <= 0) continue;
                    string label = (ReadText(fanInput.Substring(0, fanInput.Length - "_input".Length) + "_label") ?? "").Trim();
                    if (isCpu && !cpuFanAdded)
                    {
                        sink.Add("Fans", "CPU Fan", "RPM", Math.Round(rpm.Value, 0, MidpointRounding.AwayFromZero));
                        cpuFanAdded = true;
                    }
                    else if (isGpu && !gpuFanAdded)
                    {
                        sink.Add("Fans", "GPU Fan", "RPM", Math.Round(rpm.Value, 0, MidpointRounding.AwayFromZero));
                        gpuFanAdded = true;
                    }
                    else if (!sysFanAdded)
                    {
                        sink.Add("Fans", "System Fan", "RPM", Math.Round(rpm.Value, 0, MidpointRounding.AwayFromZero));
                        sysFanAdded = true;
                    }
                }

                bool cpuPowerAdded = false, gpuPowerAdded = false, sysPowerAdded = false;
                var powerFiles = SortedFiles(dir, "power*_average");
                if (powerFiles.Count == 0) powerFiles = SortedFiles(dir, "power*_input");
                foreach (string powerFile in powerFiles)
                {
                    double? micro = ReadNumber(powerFile);
                    if (!micro.HasValue || micro.Value <= 0) continue;
                    double watts = micro.Value / 1_000_000.0;
                    if (watts > 2000.0) continue;
                    if (isCpu && !cpuPowerAdded)
                    {
                        sink.Add("CPU", "CPU Package Power", "W", Math.Round(watts, 2, MidpointRounding.AwayFromZero));
                        cpuPowerAdded = true;
                    }
                    else if (isGpu && !gpuPowerAdded)
                    {
                        sink.Add("GPU", "GPU Power", "W", Math.Round(watts, 2, MidpointRounding.AwayFromZero));
                        gpuPowerAdded = true;
                    }
                    else if (!sysPowerAdded && !chipLower.Contains("battery"))
                    {
                        sink.Add("System", "System Power", "W", Math.Round(watts, 2, MidpointRounding.AwayFromZero));
                        sysPowerAdded = true;
                    }
                }
            }
        }
        catch { }
    }

    // ── GPU via sysfs (/sys/class/drm) ───────────────────────────────────────

    private void ReadGpuSysfs(Sink sink, ref bool gpuUsageAdded, ref bool gpuTempAdded, ref bool gpuMemAdded)
    {
        try
        {
            foreach (string card in SortedDirs(PathOf("sys/class/drm"), "card*"))
            {
                string cardName = Path.GetFileName(card);
                if (!Regex.IsMatch(cardName, "^card\\d+$")) continue;
                string dev = Path.Combine(card, "device");
                if (!Directory.Exists(dev)) continue;
                bool hasVendor = File.Exists(Path.Combine(dev, "vendor")) ||
                                 File.Exists(Path.Combine(dev, "gpu_busy_percent")) ||
                                 Directory.Exists(Path.Combine(dev, "hwmon"));
                if (!hasVendor) continue;

                if (!gpuTempAdded)
                {
                    foreach (string hw in SortedDirs(Path.Combine(dev, "hwmon"), "hwmon*"))
                    {
                        foreach (string tempInput in SortedFiles(hw, "temp*_input"))
                        {
                            double? millis = ReadNumber(tempInput);
                            if (!millis.HasValue) continue;
                            double temp = millis.Value / 1000.0;
                            if (temp < -40.0 || temp > 150.0) continue;
                            sink.Add("GPU", "GPU Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                            gpuTempAdded = true;
                            break;
                        }
                        if (gpuTempAdded) break;
                    }
                }

                if (!gpuUsageAdded)
                {
                    double? busy = ReadNumber(Path.Combine(dev, "gpu_busy_percent"));
                    if (busy.HasValue)
                    {
                        sink.Add("GPU", "GPU Usage", "%", Round2(Math.Clamp(busy.Value, 0.0, 100.0)));
                        gpuUsageAdded = true;
                    }
                }

                if (!gpuMemAdded)
                {
                    double? usedBytes = ReadNumber(Path.Combine(dev, "mem_info_vram_used"));
                    double? totalBytes = ReadNumber(Path.Combine(dev, "mem_info_vram_total"));
                    if (usedBytes.HasValue && totalBytes.HasValue && totalBytes.Value > 0)
                    {
                        double usedMb = usedBytes.Value / 1048576.0;
                        double totalMb = totalBytes.Value / 1048576.0;
                        sink.Add("GPU", "GPU Memory Used", "MB", Math.Round(usedMb, 1, MidpointRounding.AwayFromZero));
                        sink.Add("GPU", "GPU Memory Usage", "%", Round2(Math.Clamp(usedMb / totalMb * 100.0, 0.0, 100.0)));
                        gpuMemAdded = true;
                    }
                }
            }
        }
        catch { }
    }

    // ── Thermal zones fallback ───────────────────────────────────────────────

    private void ReadThermalZones(Sink sink, ref bool cpuTempAdded, ref bool gpuTempAdded, ref bool moboTempAdded)
    {
        try
        {
            foreach (string zone in SortedDirs(PathOf("sys/class/thermal"), "thermal_zone*"))
            {
                string type = (ReadText(Path.Combine(zone, "type")) ?? "").Trim().ToLowerInvariant();
                double? millis = ReadNumber(Path.Combine(zone, "temp"));
                if (!millis.HasValue) continue;
                double temp = millis.Value / 1000.0;
                if (temp < -40.0 || temp > 150.0) continue;
                if (!cpuTempAdded && (type.Contains("cpu") || type.Contains("x86_pkg") || type.Contains("soc") || type.Contains("k10temp") || type.Contains("coretemp")))
                {
                    sink.Add("CPU", "CPU Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                    cpuTempAdded = true;
                }
                else if (!gpuTempAdded && (type.Contains("gpu") || type.Contains("amdgpu") || type.Contains("nouveau")))
                {
                    sink.Add("GPU", "GPU Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                    gpuTempAdded = true;
                }
                else if (!moboTempAdded && (type.Contains("acpi") || type.Contains("pch") || type.Contains("board") || type.Contains("motherboard")))
                {
                    sink.Add("Motherboard", "Motherboard Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                    moboTempAdded = true;
                }
            }
        }
        catch { }
    }

    // ── NVIDIA via nvidia-smi (optional) ─────────────────────────────────────

    private void ReadNvidia(Sink sink, ref bool gpuUsageAdded, ref bool gpuTempAdded, ref bool gpuMemAdded)
    {
        if (!IsRealRoot() || !OperatingSystem.IsLinux()) return;
        if (gpuUsageAdded && gpuTempAdded && gpuMemAdded) return;
        if (_nvidiaAvailable == false) return;
        long now = Environment.TickCount64;
        if (_lastNvidiaMs != 0 && now - _lastNvidiaMs < 2000) return;
        _lastNvidiaMs = now;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=utilization.gpu,temperature.gpu,memory.used,memory.total --format=csv,noheader,nounits",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using Process p = Process.Start(psi);
            if (p == null) { _nvidiaAvailable = false; return; }
            string output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(900))
            {
                try { p.Kill(true); } catch { }
                return;
            }
            if (p.ExitCode != 0) return;
            _nvidiaAvailable = true;
            string line = "";
            foreach (string l in output.Split('\n'))
            {
                if (!string.IsNullOrWhiteSpace(l)) { line = l.Trim(); break; }
            }
            if (line.Length == 0) return;
            string[] cols = line.Split(',');
            if (cols.Length >= 4)
            {
                if (!gpuUsageAdded && double.TryParse(cols[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double util))
                {
                    sink.Add("GPU", "GPU Usage", "%", Round2(Math.Clamp(util, 0.0, 100.0)));
                    gpuUsageAdded = true;
                }
                if (!gpuTempAdded && double.TryParse(cols[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp))
                {
                    sink.Add("GPU", "GPU Temperature", "°C", Math.Round(temp, 1, MidpointRounding.AwayFromZero));
                    gpuTempAdded = true;
                }
                if (!gpuMemAdded && double.TryParse(cols[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double used) &&
                    double.TryParse(cols[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double total) && total > 0)
                {
                    sink.Add("GPU", "GPU Memory Used", "MB", Math.Round(used, 1, MidpointRounding.AwayFromZero));
                    sink.Add("GPU", "GPU Memory Usage", "%", Round2(Math.Clamp(used / total * 100.0, 0.0, 100.0)));
                    gpuMemAdded = true;
                }
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            _nvidiaAvailable = false;
        }
        catch { }
    }

    // ── Battery ──────────────────────────────────────────────────────────────

    private void ReadBattery(Sink sink)
    {
        try
        {
            string baseDir = PathOf("sys/class/power_supply");
            if (!Directory.Exists(baseDir)) return;
            var dirs = new List<string>(Directory.GetDirectories(baseDir, "BAT*"));
            dirs.Sort(StringComparer.Ordinal);
            foreach (string dir in dirs)
            {
                double? capacity = ReadNumber(Path.Combine(dir, "capacity"));
                if (!capacity.HasValue) continue;
                sink.Add("Battery", "Battery Level", "%", Round2(Math.Clamp(capacity.Value, 0.0, 100.0)));
                break;
            }
        }
        catch { }
    }
}
