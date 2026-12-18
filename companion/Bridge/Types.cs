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

/// <summary>Top 5 processes for each usage type. RAM values are in MB; CPU and GPU values are percent.</summary>
public sealed class TopProcessSnapshot
{
    public List<TopProcessItem> Cpu = new();
    public List<TopProcessItem> Ram = new();
    public List<TopProcessItem> Gpu = new();

    public List<TopProcessItem> ForKind(string kind) => kind switch
    {
        "cpu" => Cpu,
        "ram" => Ram,
        "gpu" => Gpu,
        _ => null,
    };
}
