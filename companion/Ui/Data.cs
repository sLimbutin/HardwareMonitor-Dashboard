// Chart history, sparklines, min/max and widget state (port of data.rs) and snapshot parsing.

using System.Globalization;
using System.Text.Json.Nodes;
using HardwareMonitor.Bridge;

namespace HardwareMonitor;

public sealed class SensorValue
{
    public double Value;
    public string Unit = "";
}

public sealed class WeatherData
{
    public bool Valid;
    public double Temp;
    public int Code;
    public bool Day = true;
    public string City = "";
    public double Feels = double.NaN;
    public double Humidity = double.NaN;
    public double WindKmh = double.NaN;
    public double PrecipMm = double.NaN;
    public double PressureHpa = double.NaN;
    public List<double[]> Hours = new(); // time, temp, code, precip
    public List<string[]> DayStrings = new();
    public List<double[]> Days = new(); // code, min, max

    public WeatherData Clone()
    {
        var w = (WeatherData)MemberwiseClone();
        w.Hours = new List<double[]>(Hours);
        w.Days = new List<double[]>(Days);
        w.DayStrings = new List<string[]>(DayStrings);
        return w;
    }
}

public sealed class TopProcessData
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
}

public sealed class DashSnapshot
{
    public bool Connected;
    public string Error = "";
    public string Host = "";
    public Dictionary<string, SensorValue> ById = new();
    public List<SensorEntry> Catalog = new();
    public string Game = "";
    public string Lang = "";
    public int LatencyMs;
    public long LastOkMs;
    public WeatherData Weather = new();
    public TopProcessData TopProcesses = new();

    public SensorValue GetValue(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return ById.TryGetValue(id, out SensorValue v) ? v : null;
    }

    public static (double num, string unit) ParseValueAndUnit(string raw)
    {
        string clean = (raw ?? "").Replace(',', '.').Trim();
        int i = 0;
        if (i < clean.Length && (clean[i] == '+' || clean[i] == '-')) i++;
        int startDigits = i;
        while (i < clean.Length && char.IsAsciiDigit(clean[i])) i++;
        int end = 0;
        if (i > startDigits)
        {
            if (i < clean.Length && clean[i] == '.')
            {
                i++;
                while (i < clean.Length && char.IsAsciiDigit(clean[i])) i++;
            }
            end = i;
        }
        if (end == 0) return (0.0, "");
        if (!double.TryParse(clean.Substring(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out double num)) num = 0;
        return (num, clean.Substring(end).Trim());
    }

    private static double AsNum(JsonNode n, double def = double.NaN)
    {
        if (n == null) return def;
        try
        {
            if (n is JsonValue jv)
            {
                if (jv.TryGetValue<double>(out double d)) return d;
                if (jv.TryGetValue<long>(out long l)) return l;
                if (jv.TryGetValue<string>(out string s) && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return p;
            }
        }
        catch { }
        return def;
    }

    public static WeatherData ParseWeather(JsonNode w)
    {
        var data = new WeatherData();
        if (w is not JsonObject o) return data;
        data.Valid = true;
        double num(string k, double def = double.NaN) => o.TryGetPropertyValue(k, out JsonNode n) ? AsNum(n, def) : def;
        data.Temp = num("t", 0);
        data.Code = (int)num("c", 0);
        data.Day = num("d", 1) != 0;
        data.City = o["city"] is JsonValue cv && cv.TryGetValue<string>(out string cs) ? cs : "";
        data.Feels = num("f");
        data.Humidity = num("h");
        data.WindKmh = num("w");
        data.PrecipMm = num("pr");
        data.PressureHpa = num("p");
        if (o["hours"] is JsonArray hours)
        {
            foreach (JsonNode h in hours)
            {
                if (h is JsonArray ha && ha.Count >= 4)
                {
                    double t = AsNum(ha[1], 0), c = AsNum(ha[2], 0), pp = AsNum(ha[3], -1);
                    data.Hours.Add(new[] { t, c, pp });
                }
            }
        }
        if (o["days"] is JsonArray days)
        {
            foreach (JsonNode d in days)
            {
                if (d is JsonArray da && da.Count >= 4)
                {
                    data.Days.Add(new[] { AsNum(da[1], 0), AsNum(da[2], 0), AsNum(da[3], 0) });
                }
            }
        }
        return data;
    }

    public static DashSnapshot Parse(string text, string host, int latencyMs)
    {
        var snap = new DashSnapshot { Host = host, LatencyMs = latencyMs, Connected = true, LastOkMs = Model.UnixMs() };
        JsonNode root;
        try { root = JsonNode.Parse(text); } catch { throw new FormatException(Loc.T("Invalid sensor data")); }
        if (root is not JsonObject o) throw new FormatException(Loc.T("Invalid sensor data"));
        bool ok = o["ok"] != null && o["ok"].GetValue<bool>();
        string err = o["error"] is JsonValue ev && ev.TryGetValue<string>(out string es) ? es : "";
        if (!ok)
        {
            snap.Connected = false;
            snap.Error = err.Length > 0 ? err : Loc.T("Sensor engine error");
            return snap;
        }
        snap.Game = o["game"] is JsonValue gv && gv.TryGetValue<string>(out string gs) ? gs : "";
        snap.Lang = o["lang"] is JsonValue lv && lv.TryGetValue<string>(out string ls) ? ls : "";
        snap.Weather = ParseWeather(o["weather"]);
        snap.TopProcesses = ParseTopProcesses(o["procs"]);
        if (o["sensors"] is JsonArray arr)
        {
            foreach (JsonNode row in arr)
            {
                if (row is not JsonArray a || a.Count < 5) continue;
                string id = StrOf(a[0]);
                string group = StrOf(a[1]);
                string name = StrOf(a[2]);
                string unit = StrOf(a[3]);
                double val = 0;
                JsonNode vnode = a[4];
                if (vnode is JsonValue jv)
                {
                    if (jv.TryGetValue<double>(out double d)) val = d;
                    else if (jv.TryGetValue<long>(out long l)) val = l;
                    else if (jv.TryGetValue<string>(out string s))
                    {
                        var (n, u) = ParseValueAndUnit(s);
                        val = n;
                        if (u.Length > 0) unit = u;
                    }
                }
                if (string.IsNullOrEmpty(id)) continue;
                snap.Catalog.Add(new SensorEntry { Id = id, Group = group, Name = name, Unit = unit });
                snap.ById[id] = new SensorValue { Value = val, Unit = unit };
            }
        }
        return snap;
    }

    public static TopProcessData ParseTopProcesses(JsonNode n)
    {
        var data = new TopProcessData();
        if (n is not JsonObject o) return data;
        static List<TopProcessItem> ParseList(JsonNode node)
        {
            var list = new List<TopProcessItem>();
            if (node is not JsonArray arr) return list;
            foreach (JsonNode row in arr)
            {
                if (row is not JsonArray a || a.Count < 2) continue;
                string name = StrOf(a[0]);
                double val = AsNum(a[1], 0.0);
                if (name.Length == 0 || !double.IsFinite(val)) continue;
                list.Add(new TopProcessItem { Name = name, Value = val });
            }
            if (list.Count > 5) list.RemoveRange(5, list.Count - 5);
            return list;
        }
        data.Cpu = ParseList(o.TryGetPropertyValue("cpu", out JsonNode cpu) ? cpu : null);
        data.Ram = ParseList(o.TryGetPropertyValue("ram", out JsonNode ram) ? ram : null);
        data.Gpu = ParseList(o.TryGetPropertyValue("gpu", out JsonNode gpu) ? gpu : null);
        data.Vram = ParseList(o.TryGetPropertyValue("vram", out JsonNode vram) ? vram : null);
        return data;
    }

    private static string StrOf(JsonNode n)
    {
        if (n is JsonValue jv)
        {
            if (jv.TryGetValue<string>(out string s)) return s ?? "";
            return n.ToString();
        }
        return "";
    }
}

public sealed class WidgetLast
{
    public double Frac;
    public string Color = "";
    public string Min = "";
    public string Max = "";
    public string Text = "";
    public bool HideRange;
}

public sealed class DataCache
{
    private const int MAX_BUCKETS = 240;

    private sealed class TimedSeries
    {
        public long WindowMs;
        public List<(long bucket, double val)> Buckets = new();
    }

    private readonly Dictionary<string, List<double>> _histories = new();
    private readonly Dictionary<string, long> _histTick = new();
    private readonly Dictionary<string, TimedSeries> _timed = new();
    private readonly Dictionary<string, List<double>> _spark = new();
    private readonly Dictionary<string, long> _sparkTick = new();
    private readonly Dictionary<string, double[]> _minmax = new();
    private readonly Dictionary<string, string[]> _minmaxText = new();
    private readonly Dictionary<string, double> _widgetPeak = new();
    private readonly Dictionary<string, WidgetLast> _widgetLast = new();
    private readonly Dictionary<string, string> _lastChart = new();
    private readonly Dictionary<string, string> _lastSensor = new();

    public static string ChartKey(CardSpec card, ChartSpec ch) => card.Id + ":" + ch.Id;

    public void Clear()
    {
        _histories.Clear();
        _histTick.Clear();
        _timed.Clear();
        _spark.Clear();
        _sparkTick.Clear();
        _minmax.Clear();
        _minmaxText.Clear();
        _widgetPeak.Clear();
        _widgetLast.Clear();
        _lastChart.Clear();
        _lastSensor.Clear();
    }

    public void SampleLayout(LayoutModel layout, DashSnapshot snap, long nowMs)
    {
        foreach (CardSpec c in layout.Cards) SampleCard(layout, c, snap, nowMs);
        foreach (Profile p in layout.Profiles)
            foreach (CardSpec c in p.Cards) SampleCard(layout, c, snap, nowMs);
    }

    public void SampleCard(LayoutModel layout, CardSpec card, DashSnapshot snap, long nowMs)
    {
        foreach (ChartSpec ch in card.Charts)
        {
            string key = ChartKey(card, ch);
            SensorValue val = snap.GetValue(ch.SensorId);
            if (val == null) continue;
            string text = Model.FormatValue(val.Value, val.Unit, ch.Convert, ch.Decimals);
            double numeric = Model.ConvertNumeric(val.Value, val.Unit, ch.Convert);
            _lastChart[key] = text;
            double? colorVal = null;
            if (ch.DynamicColor != null && ch.DynamicColor.Enabled && !string.IsNullOrEmpty(ch.DynamicColor.ColorSensorId))
            {
                SensorValue cv = snap.GetValue(ch.DynamicColor.ColorSensorId);
                if (cv != null) colorVal = Model.ConvertNumeric(cv.Value, cv.Unit, ch.DynamicColor.ColorSensorConvert);
            }
            string col = Model.ChartColor(ch, numeric, colorVal);
            if (ch.IsWidget())
            {
                double[] range = Model.WidgetRange(ch, numeric, val.Unit, _widgetPeak, key);
                double frac = (numeric - range[0]) / (range[1] - range[0]);
                if (!double.IsFinite(frac)) frac = 0.0;
                frac = Math.Clamp(frac, 0.0, 1.0);
                _widgetLast[key] = new WidgetLast
                {
                    Frac = frac, Color = col,
                    Min = Model.FmtRangeNum(range[0]), Max = Model.FmtRangeNum(range[1]), Text = text,
                    HideRange = Model.IsPercentSensor(val.Unit, ch.Convert),
                };
            }
            else if (ch.HistoryMinutes > 0)
            {
                long window = Math.Max((long)ch.HistoryMinutes * 60000L, 60000L);
                long bucketMs = Math.Max(window / MAX_BUCKETS, 1000L);
                long b = nowMs / bucketMs;
                if (!_timed.TryGetValue(key, out TimedSeries entry))
                {
                    entry = new TimedSeries { WindowMs = window };
                    _timed[key] = entry;
                }
                if (entry.WindowMs != window)
                {
                    entry.WindowMs = window;
                    entry.Buckets.Clear();
                }
                if (entry.Buckets.Count > 0 && entry.Buckets[^1].bucket == b)
                    entry.Buckets[^1] = (b, numeric);
                else
                    entry.Buckets.Add((b, numeric));
                while (entry.Buckets.Count > MAX_BUCKETS) entry.Buckets.RemoveAt(0);
                int drop = 0;
                while (drop + 1 < entry.Buckets.Count && nowMs - entry.Buckets[drop].bucket * bucketMs > window) drop++;
                if (drop > 0) entry.Buckets.RemoveRange(0, drop);
            }
            else
            {
                if (!_histories.TryGetValue(key, out List<double> list))
                {
                    list = new List<double>();
                    _histories[key] = list;
                }
                int maxPts = Math.Max(layout.ChartMaxPoints, 5);
                // The sensor stream can deliver 4 snapshots per second; keep chart history at ~1 sample per second.
                long lastSample = _histTick.TryGetValue(key, out long ht) ? ht : 0;
                if (lastSample == 0 || nowMs - lastSample >= 900 || nowMs < lastSample)
                {
                    _histTick[key] = nowMs;
                    list.Add(numeric);
                    while (list.Count > maxPts) list.RemoveAt(0);
                }
            }
            if (!string.IsNullOrEmpty(ch.SensorId2) && ch.SensorId2 != ch.SensorId && !ch.IsWidget())
            {
                SensorValue val2 = snap.GetValue(ch.SensorId2);
                if (val2 != null)
                    SampleExtraSeries(layout, key + ":2", Model.ConvertNumeric(val2.Value, val2.Unit, ch.Convert), ch, nowMs);
            }
        }
        foreach (SensorSpec s in card.Sensors)
        {
            SensorValue val = snap.GetValue(s.SensorId);
            if (val == null) continue;
            _lastSensor[s.Id] = Model.FormatValue(val.Value, val.Unit, s.Convert, s.Decimals);
            double numeric = Model.ConvertNumeric(val.Value, val.Unit, s.Convert);
            if (s.Sparkline)
            {
                if (!_spark.TryGetValue(s.Id, out List<double> sh))
                {
                    sh = new List<double>();
                    _spark[s.Id] = sh;
                }
                long lastSpark = _sparkTick.TryGetValue(s.Id, out long st) ? st : 0;
                if (lastSpark == 0 || nowMs - lastSpark >= 900 || nowMs < lastSpark)
                {
                    _sparkTick[s.Id] = nowMs;
                    sh.Add(numeric);
                    while (sh.Count > 30) sh.RemoveAt(0);
                }
            }
            if (!_minmax.TryGetValue(s.Id, out double[] mm))
            {
                mm = new[] { numeric, numeric };
                _minmax[s.Id] = mm;
            }
            if (numeric < mm[0]) mm[0] = numeric;
            if (numeric > mm[1]) mm[1] = numeric;
            _minmaxText[s.Id] = new[]
            {
                Model.FormatConverted(mm[0], val.Unit, s.Convert, s.Decimals),
                Model.FormatConverted(mm[1], val.Unit, s.Convert, s.Decimals),
            };
        }
    }

    private void SampleExtraSeries(LayoutModel layout, string key, double numeric, ChartSpec ch, long nowMs)
    {
        if (ch.HistoryMinutes > 0)
        {
            long window = Math.Max((long)ch.HistoryMinutes * 60000L, 60000L);
            long bucketMs = Math.Max(window / MAX_BUCKETS, 1000L);
            long b = nowMs / bucketMs;
            if (!_timed.TryGetValue(key, out TimedSeries entry))
            {
                entry = new TimedSeries { WindowMs = window };
                _timed[key] = entry;
            }
            if (entry.WindowMs != window)
            {
                entry.WindowMs = window;
                entry.Buckets.Clear();
            }
            if (entry.Buckets.Count > 0 && entry.Buckets[^1].bucket == b)
                entry.Buckets[^1] = (b, numeric);
            else
                entry.Buckets.Add((b, numeric));
            while (entry.Buckets.Count > MAX_BUCKETS) entry.Buckets.RemoveAt(0);
            int drop = 0;
            while (drop + 1 < entry.Buckets.Count && nowMs - entry.Buckets[drop].bucket * bucketMs > window) drop++;
            if (drop > 0) entry.Buckets.RemoveRange(0, drop);
        }
        else
        {
            if (!_histories.TryGetValue(key, out List<double> list))
            {
                list = new List<double>();
                _histories[key] = list;
            }
            int maxPts = Math.Max(layout.ChartMaxPoints, 5);
            long lastSample = _histTick.TryGetValue(key, out long ht) ? ht : 0;
            if (lastSample == 0 || nowMs - lastSample >= 900 || nowMs < lastSample)
            {
                _histTick[key] = nowMs;
                list.Add(numeric);
                while (list.Count > maxPts) list.RemoveAt(0);
            }
        }
    }

    private List<double> LineDataForKey(string key, ChartSpec ch, bool ignoreHistory)
    {
        if (ch.HistoryMinutes > 0 && !ignoreHistory)
        {
            if (_timed.TryGetValue(key, out TimedSeries t)) return t.Buckets.Select(b => b.val).ToList();
            return new List<double>();
        }
        return _histories.TryGetValue(key, out List<double> l) ? new List<double>(l) : new List<double>();
    }

    public List<double> LineData(CardSpec card, ChartSpec ch, bool ignoreHistory)
    {
        return LineDataForKey(ChartKey(card, ch), ch, ignoreHistory);
    }

    public List<double> LineData2(CardSpec card, ChartSpec ch, bool ignoreHistory)
    {
        return LineDataForKey(ChartKey(card, ch) + ":2", ch, ignoreHistory);
    }

    public List<double> SparkData(SensorSpec s) => _spark.TryGetValue(s.Id, out List<double> l) ? new List<double>(l) : new List<double>();

    public (string, string) MinMax(SensorSpec s) => _minmaxText.TryGetValue(s.Id, out string[] v) ? (v[0], v[1]) : ("--", "--");

    public string ChartText(CardSpec card, ChartSpec ch) => _lastChart.TryGetValue(ChartKey(card, ch), out string s) ? s : null;

    public string SensorText(SensorSpec s) => _lastSensor.TryGetValue(s.Id, out string v) ? v : null;

    public WidgetLast Widget(CardSpec card, ChartSpec ch) => _widgetLast.TryGetValue(ChartKey(card, ch), out WidgetLast w) ? w : null;

    public void SetWidget(string key, WidgetLast wl) => _widgetLast[key] = wl;

    public double[] ComputeWidgetRange(ChartSpec ch, double value, string unit, string key) => Model.WidgetRange(ch, value, unit, _widgetPeak, key);
}
