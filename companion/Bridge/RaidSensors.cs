// Port of bridge/raid.rs: AMD RAIDXpert2 arrays and physical members through rcadm.exe.
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace HardwareMonitor.Bridge;

public sealed class AmdRaidSensors
{
    private sealed class RaidValue
    {
        public string Group = "";
        public string Label = "";
        public string Unit = "";
        public double Value;
    }

    private sealed class SmartAttr
    {
        public int Id;
        public string Name = "";
        public int Threshold;
        public int Current;
        public string Status = "";
        public double Raw;
    }

    private sealed class DiskInfo
    {
        public int Number;
        public string State = "";
        public string Model = "";
        public string Serial = "";
        public string Firmware = "";
        public double SizeGb = double.NaN;
        public List<SmartAttr> Attributes = new();
    }

    private sealed class ArrayInfo
    {
        public int Number;
        public string Type = "";
        public string Letter = "";
        public string State = "";
        public double SizeGb = double.NaN;
        public string Id = "";
        public string Task = "";
        public string Name = "";
    }

    private readonly string _rcadmPath;
    private List<RaidValue> _snapshot = new();
    private double _lastPoll = -100.0;
    private readonly Stopwatch _t0 = Stopwatch.StartNew();

    private AmdRaidSensors(string path)
    {
        _rcadmPath = path;
    }

    public static AmdRaidSensors Create()
    {
        try
        {
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? "C:\\Program Files (x86)";
            string pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? "C:\\Program Files";
            string[] candidates =
            {
                pf86 + "\\RAIDXpert2\\rcadm.exe",
                pf + "\\RAIDXpert2\\rcadm.exe",
                pf86 + "\\AMD\\RAIDXpert2\\rcadm.exe",
                pf + "\\AMD\\RAIDXpert2\\rcadm.exe",
            };
            foreach (string c in candidates)
            {
                if (File.Exists(c)) return new AmdRaidSensors(c);
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    public void Read(Sink sink)
    {
        try
        {
            if (_rcadmPath == null) return;
            double now = _t0.Elapsed.TotalSeconds;
            if (now - _lastPoll >= 12.0)
            {
                _lastPoll = now;
                Poll();
            }
            foreach (RaidValue v in _snapshot) sink.Add(v.Group, v.Label, v.Unit, v.Value);
        }
        catch
        {
            // never throw out of Read
        }
    }

    private string Run(params string[] args)
    {
        if (_rcadmPath == null) return "";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _rcadmPath,
                Arguments = string.Join(" ", args),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using Process p = Process.Start(psi);
            if (p == null) return "";
            try { p.StandardInput.Close(); } catch { }
            Task<string> outTask = p.StandardOutput.ReadToEndAsync();
            Task<string> errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(6000))
            {
                try { p.Kill(); } catch { }
                try { p.WaitForExit(2000); } catch { }
                return "";
            }
            string output = outTask.GetAwaiter().GetResult();
            _ = errTask;
            return p.ExitCode == 0 ? output : "";
        }
        catch
        {
            return "";
        }
    }

    private void Poll()
    {
        string qa = Run("-M", "-qa");
        if (qa.Length == 0) return;
        List<ArrayInfo> arrays = ParseArrays(qa);
        SortedDictionary<int, DiskInfo> disks = ParseDisks(qa);
        string smart = Run("-M", "-sg", "-d", "*", "--attributes");
        if (smart.Length != 0) ParseSmart(smart, disks);

        var next = new List<RaidValue>();
        foreach (DiskInfo d in disks.Values)
        {
            string group = $"AMD-RAID Disk {d.Number}: {d.Model}";
            if (d.Serial.Length > 0) group += $" ({d.Serial})";
            double online = d.State.Equals("Online", StringComparison.OrdinalIgnoreCase) ? 1.0 : 0.0;
            next.Add(Make(group, "Online", "Yes/No", online));
            if (d.SizeGb > 0.0) next.Add(Make(group, "Capacity", "GB", d.SizeGb));
            bool failed = false;
            double temp = double.NaN;
            foreach (SmartAttr a in d.Attributes)
            {
                if (UpperAscii(a.Status).Contains("FAIL")) failed = true;
                if (a.Id == 0xC2 || a.Id == 0xBE)
                {
                    if (double.IsNaN(temp) || a.Id == 0xC2) temp = a.Raw;
                }
                else if (a.Id == 0x09)
                {
                    next.Add(Make(group, "Power On Hours", "h", a.Raw));
                }
                else if (a.Id == 0x0C)
                {
                    next.Add(Make(group, "Power On Count", "", a.Raw));
                }
                string name = a.Name.Length == 0 ? $"Attribute 0x{a.Id:X2}" : a.Name;
                next.Add(Make(group, $"S.M.A.R.T. {name}", "", a.Raw));
            }
            if (!double.IsNaN(temp)) next.Add(Make(group, "Drive Temperature", "°C", temp));
            next.Add(Make(group, "Drive Failure", "Yes/No", failed ? 1.0 : 0.0));
            next.Add(Make(group, "Drive Warning", "Yes/No", failed ? 1.0 : 0.0));
        }
        foreach (ArrayInfo a in arrays)
        {
            string group = $"AMD-RAID Array {a.Number}";
            if (a.Name.Length > 0) group += $": {a.Name}";
            if (a.Letter.Length > 0) group += $" ({a.Letter})";
            bool ok = a.State.Equals("NORMAL", StringComparison.OrdinalIgnoreCase) || a.State.Equals("OPTIMAL", StringComparison.OrdinalIgnoreCase);
            next.Add(Make(group, "Healthy", "Yes/No", ok ? 1.0 : 0.0));
            if (a.SizeGb > 0.0) next.Add(Make(group, "Size", "GB", a.SizeGb));
            bool rebuilding = a.Task.Length > 0 && !UpperAscii(a.Task).Contains("NOT_ACTIVE");
            next.Add(Make(group, "Rebuild Running", "Yes/No", rebuilding ? 1.0 : 0.0));
        }
        _snapshot = next;
    }

    private static RaidValue Make(string group, string label, string unit, double value) =>
        new RaidValue { Group = group, Label = label, Unit = unit, Value = value };

    // ── Parsing helpers ──────────────────────────────────────────────────────

    private static string LowerAscii(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(c >= 'A' && c <= 'Z' ? (char)(c + 32) : c);
        return sb.ToString();
    }

    private static string UpperAscii(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(c >= 'a' && c <= 'z' ? (char)(c - 32) : c);
        return sb.ToString();
    }

    private static bool IsAsciiWs(char c) => c == ' ' || c == '\t' || c == '\n' || c == '\x0C' || c == '\r';
    private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';
    private static bool IsHexDigit(char c) => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

    private static string[] SplitWs(string s) => s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

    private static double ParseSizeGb(string s)
    {
        string t = s.TrimStart();
        int i = 0;
        while (i < t.Length && (IsAsciiDigit(t[i]) || t[i] == '.')) i++;
        if (i == 0) return double.NaN;
        if (!double.TryParse(t.Substring(0, i), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return double.NaN;
        while (i < t.Length && IsAsciiWs(t[i])) i++;
        if (i >= t.Length) return double.NaN;
        char c = char.ToUpperInvariant(t[i]);
        double mult;
        if (c == 'K' || c == 'M' || c == 'G' || c == 'T')
        {
            i++;
            if (i >= t.Length || char.ToUpperInvariant(t[i]) != 'B') return double.NaN;
            mult = c switch
            {
                'T' => 1000.0,
                'G' => 1.0,
                'M' => 1.0 / 1000.0,
                _ => 1.0 / 1000000.0,
            };
        }
        else if (c == 'B')
        {
            mult = 1.0 / 1e9;
        }
        else return double.NaN;
        return v * mult;
    }

    private static bool IsSizeToken(string t)
    {
        if (t.Length < 2) return false;
        char last = char.ToUpperInvariant(t[t.Length - 1]);
        if (last != 'B') return false;
        char unit = char.ToUpperInvariant(t[t.Length - 2]);
        if (!(unit == 'K' || unit == 'M' || unit == 'G' || unit == 'T')) return false;
        for (int i = 0; i < t.Length - 2; i++)
        {
            if (!(IsAsciiDigit(t[i]) || t[i] == '.')) return false;
        }
        return t.Length - 2 > 0;
    }

    private static bool IsLetterToken(string t)
    {
        return t.Length == 2 && ((t[0] >= 'a' && t[0] <= 'z') || (t[0] >= 'A' && t[0] <= 'Z')) && t[1] == ':';
    }

    private static SortedDictionary<int, DiskInfo> ParseDisks(string text)
    {
        var map = new SortedDictionary<int, DiskInfo>();
        string cleaned = text.Replace("\r", "");
        bool inDisks = false;
        bool header = false;
        foreach (string raw in cleaned.Split('\n'))
        {
            string line = raw.TrimEnd();
            string lower = LowerAscii(line);
            if (lower.Contains("<disk list>")) { inDisks = true; header = false; continue; }
            if (lower.Contains("<array list>")) { inDisks = false; continue; }
            if (!inDisks) continue;
            if (!header)
            {
                string tl = LowerAscii(line.TrimStart());
                if (tl.StartsWith("disk", StringComparison.Ordinal) && lower.Contains("state")) header = true;
                continue;
            }
            if (line.TrimStart().StartsWith("----", StringComparison.Ordinal)) continue;
            if (line.Trim().Length == 0) continue;
            string[] t = SplitWs(line.Trim());
            if (t.Length < 17) continue;
            if (!int.TryParse(t[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int num)) continue;
            int modelStart = 14;
            int modelEnd = t.Length - 3;
            string model = "";
            if (modelEnd >= modelStart)
            {
                var parts = new string[modelEnd - modelStart + 1];
                Array.Copy(t, modelStart, parts, 0, parts.Length);
                model = string.Join(" ", parts).Trim();
            }
            var d = new DiskInfo
            {
                Number = num,
                State = t[1],
                SizeGb = ParseSizeGb(t[5]),
                Firmware = t[t.Length - 2],
                Serial = t[t.Length - 1],
                Model = model.Length == 0 ? $"Disk {num}" : model,
            };
            map[num] = d;
        }
        return map;
    }

    private static List<ArrayInfo> ParseArrays(string text)
    {
        var list = new List<ArrayInfo>();
        string cleaned = text.Replace("\r", "");
        bool inArrays = false;
        bool header = false;
        foreach (string raw in cleaned.Split('\n'))
        {
            string line = raw.TrimEnd();
            string lower = LowerAscii(line);
            if (lower.Contains("<array list>")) { inArrays = true; header = false; continue; }
            if (!inArrays) continue;
            if (!header)
            {
                string tl = LowerAscii(line.TrimStart());
                if (tl.StartsWith("a", StringComparison.Ordinal) && lower.Contains("type")) header = true;
                continue;
            }
            if (line.TrimStart().StartsWith("--", StringComparison.Ordinal)) continue;
            if (line.Trim().Length == 0) continue;
            string[] t = SplitWs(line.Trim());
            if (t.Length < 9) continue;
            if (!int.TryParse(t[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int num)) continue;
            var a = new ArrayInfo { Number = num, SizeGb = double.NaN };
            if (t.Length > 1) a.Type = t[1];
            int sizeIdx = -1;
            for (int i = 0; i < t.Length; i++)
            {
                if (IsSizeToken(t[i])) { sizeIdx = i; break; }
                if (IsLetterToken(t[i]) && a.Letter.Length == 0) a.Letter = t[i];
            }
            if (sizeIdx >= 0)
            {
                a.SizeGb = ParseSizeGb(t[sizeIdx]);
                if (sizeIdx >= 1) a.State = t[sizeIdx - 1];
                int idx = sizeIdx + 1;
                if (idx < t.Length && (t[idx].Equals("YES", StringComparison.OrdinalIgnoreCase) || t[idx].Equals("NO", StringComparison.OrdinalIgnoreCase))) idx++;
                if (idx < t.Length) { a.Id = t[idx]; idx++; }
                if (idx < t.Length) a.Task = t[idx];
            }
            int noIdx = -1;
            for (int i = t.Length - 1; i >= 0; i--)
            {
                if (t[i].Equals("No", StringComparison.OrdinalIgnoreCase)) { noIdx = i; break; }
            }
            if (noIdx >= 0 && noIdx + 1 < t.Length)
            {
                var parts = new string[t.Length - (noIdx + 1)];
                Array.Copy(t, noIdx + 1, parts, 0, parts.Length);
                string nm = string.Join(" ", parts).Trim();
                if (nm != "...") a.Name = nm;
            }
            list.Add(a);
        }
        return list;
    }

    private static int ParseDiskHeader(string line)
    {
        if (line.Length == 0 || line[0] != '+') return -1;
        int i = 1;
        while (i < line.Length && IsAsciiWs(line[i])) i++;
        if (i >= line.Length) return -1;
        string rest = line.Substring(i);
        if (rest.Length < 4 || !rest.Substring(0, 4).Equals("disk", StringComparison.OrdinalIgnoreCase)) return -1;
        int j = i + 4;
        if (j >= line.Length || !IsAsciiWs(line[j])) return -1;
        while (j < line.Length && IsAsciiWs(line[j])) j++;
        int start = j;
        while (j < line.Length && IsAsciiDigit(line[j])) j++;
        if (j == start) return -1;
        if (!int.TryParse(line.Substring(start, j - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int num)) return -1;
        while (j < line.Length && IsAsciiWs(line[j])) j++;
        return j < line.Length && line[j] == '+' ? num : -1;
    }

    private static int SkipWs(string b, int i)
    {
        while (i < b.Length && IsAsciiWs(b[i])) i++;
        return i;
    }

    private static bool ReadDigits(string b, int i, out ulong value, out int end)
    {
        i = SkipWs(b, i);
        int start = i;
        ulong v = 0;
        while (i < b.Length && IsAsciiDigit(b[i]))
        {
            ulong d = (ulong)(b[i] - '0');
            if (v > (ulong.MaxValue - d) / 10UL) v = ulong.MaxValue;
            else v = v * 10UL + d;
            i++;
        }
        end = i;
        value = v;
        return i != start;
    }

    private static int FindFrom(string lower, string needle, int from)
    {
        if (from < 0 || from >= lower.Length) return -1;
        return lower.IndexOf(needle, from, StringComparison.Ordinal);
    }

    private static SmartAttr ParseAttr(string line)
    {
        string lower = LowerAscii(line);
        int p = FindFrom(lower, "attribute id:", 0);
        if (p < 0) return null;
        p = SkipWs(line, p + "attribute id:".Length);
        if (p + 2 > line.Length || lower.Substring(p, 2) != "0x") return null;
        p += 2;
        int hs = p;
        while (p < line.Length && IsHexDigit(line[p])) p++;
        if (p == hs) return null;
        if (!int.TryParse(lower.Substring(hs, p - hs), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int id)) return null;
        p = SkipWs(line, p);
        if (p >= line.Length || line[p] != '(') return null;
        int open = p + 1;
        int close = line.IndexOf(')', open);
        if (close < 0) return null;
        string name = string.Join(" ", SplitWs(line.Substring(open, close - open)));
        p = close + 1;
        string lower2 = LowerAscii(line);
        int tp = FindFrom(lower2, "threshold value:", p);
        if (tp < 0) return null;
        if (!ReadDigits(line, tp + "threshold value:".Length, out ulong threshold, out int pos)) return null;
        int cp = FindFrom(lower2, "current value:", pos);
        if (cp < 0) return null;
        if (!ReadDigits(line, cp + "current value:".Length, out ulong current, out int pos2)) return null;
        pos2 = SkipWs(line, pos2);
        if (pos2 >= line.Length || line[pos2] != '(') return null;
        int sopen = pos2 + 1;
        int sclose = line.IndexOf(')', sopen);
        if (sclose < 0) return null;
        string status = line.Substring(sopen, sclose - sopen).Trim();
        int rp = FindFrom(lower2, "raw value:", sclose);
        if (rp < 0) return null;
        if (!ReadDigits(line, rp + "raw value:".Length, out ulong raw, out _)) return null;
        return new SmartAttr
        {
            Id = id,
            Name = name,
            Threshold = unchecked((int)threshold),
            Current = unchecked((int)current),
            Status = status,
            Raw = (double)raw,
        };
    }

    private static void ParseSmart(string text, SortedDictionary<int, DiskInfo> disks)
    {
        string cleaned = text.Replace("\r", "");
        int? current = null;
        foreach (string raw in cleaned.Split('\n'))
        {
            string line = raw.Trim();
            int hdr = ParseDiskHeader(line);
            if (hdr >= 0)
            {
                if (!disks.TryGetValue(hdr, out DiskInfo d))
                {
                    d = new DiskInfo { Number = hdr, Model = $"Disk {hdr}", SizeGb = double.NaN };
                    disks[hdr] = d;
                }
                current = hdr;
                continue;
            }
            if (current == null) continue;
            SmartAttr attr = ParseAttr(line);
            if (attr != null && disks.TryGetValue(current.Value, out DiskInfo cur)) cur.Attributes.Add(attr);
        }
    }
}
