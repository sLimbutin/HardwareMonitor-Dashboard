// Shared sensor types used by all reader modules (port of bridge/types.rs).
using System.Text;

namespace HardwareMonitor.Bridge;

public sealed class SensorEntry
{
    public string Id = "";
    public string Group = "";
    public string Name = "";
    public string Unit = "";
}

/// Collected sensor rows for one read cycle.
public sealed class Sink
{
    public List<SensorEntry> Entries = new();
    public List<double> Values = new();
    public HashSet<string> Seen = new();

    /// Adds one sensor with the HWiNFO-style catalog ID: "remotehw_" + (group + "_" + label with whitespace runs -> "_").
    public void Add(string group, string label, string unit, double value)
    {
        if (string.IsNullOrEmpty(label) || !double.IsFinite(value)) return;
        string raw = group + "_" + label;
        var squeezed = new StringBuilder(raw.Length);
        bool inWs = false;
        foreach (char c in raw)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!inWs) squeezed.Append('_');
                inWs = true;
            }
            else
            {
                squeezed.Append(c);
                inWs = false;
            }
        }
        string uid = "remotehw_" + squeezed;
        string id = uid;
        int n = 2;
        while (!Seen.Add(id))
        {
            id = uid + "_" + n;
            n++;
        }
        Entries.Add(new SensorEntry { Id = id, Group = group, Name = label, Unit = unit });
        double rounded = Math.Round(value * 10000.0, MidpointRounding.AwayFromZero) / 10000.0;
        Values.Add(rounded);
    }

    /// Adds a sensor with an explicit ID (used by RTSS/demo rows).
    public void AddId(string id, string group, string label, string unit, double value)
    {
        if (!Seen.Add(id)) return;
        Entries.Add(new SensorEntry { Id = id, Group = group, Name = label, Unit = unit });
        Values.Add(value);
    }
}

public sealed class TopProcessItem
{
    public string Name = "";
    public double Value;
}

/// <summary>Top 5 processes for each usage type. RAM and VRAM values are in MB; CPU and GPU values are percent.</summary>
public sealed class TopProcessSnapshot
{
    public List<TopProcessItem> Cpu = new();
    public List<TopProcessItem> Ram = new();
    public List<TopProcessItem> Gpu = new();
    public List<TopProcessItem> Vram = new();

    public List<TopProcessItem> ForKind(string kind) => kind switch
    {
        "cpu" => Cpu,
        "ram" => Ram,
        "gpu" => Gpu,
        "vram" => Vram,
        _ => null,
    };

    public static TopProcessSnapshot Demo()
    {
        return new TopProcessSnapshot
        {
            Cpu = new List<TopProcessItem>
            {
                new() { Name = "chrome", Value = 18.4 },
                new() { Name = "HardwareMonitorCompanion", Value = 6.2 },
                new() { Name = "explorer", Value = 2.1 },
                new() { Name = "Discord", Value = 1.4 },
                new() { Name = "steam", Value = 0.8 },
            },
            Ram = new List<TopProcessItem>
            {
                new() { Name = "chrome", Value = 1840.0 },
                new() { Name = "explorer", Value = 420.0 },
                new() { Name = "Discord", Value = 380.0 },
                new() { Name = "steam", Value = 310.0 },
                new() { Name = "HardwareMonitorCompanion", Value = 120.0 },
            },
            Gpu = new List<TopProcessItem>
            {
                new() { Name = "chrome", Value = 22.5 },
                new() { Name = "dwm", Value = 8.1 },
                new() { Name = "explorer", Value = 2.4 },
                new() { Name = "Discord", Value = 1.2 },
                new() { Name = "steam", Value = 0.6 },
            },
            Vram = new List<TopProcessItem>
            {
                new() { Name = "chrome", Value = 1536.0 },
                new() { Name = "HardwareMonitorCompanion", Value = 240.0 },
                new() { Name = "explorer", Value = 180.0 },
                new() { Name = "Discord", Value = 160.0 },
                new() { Name = "steam", Value = 96.0 },
            },
        };
    }
}

/// Frame-rate sample. RTSS is Windows-only; other platforms return an inactive sample.
public sealed class RtssSample
{
    public bool RtssRunning;
    public bool Active;
    public string App = "";
    public double Fps;
    public double FrameTimeMs;
    public double Low1Fps;
    public List<string> Apps = new();

    public RtssSample Clone() => new()
    {
        RtssRunning = RtssRunning,
        Active = Active,
        App = App,
        Fps = Fps,
        FrameTimeMs = FrameTimeMs,
        Low1Fps = Low1Fps,
        Apps = new List<string>(Apps),
    };
}
