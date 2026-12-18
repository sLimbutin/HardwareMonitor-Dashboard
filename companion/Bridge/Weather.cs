// Port of weather.rs (windows-bridge/Weather.cs): current weather and short forecast from Open-Meteo
// (free, no API key). The location comes from the public IP address and is cached for 6 hours.
// Weather is refreshed every 10 minutes in the background and never blocks sensor reads.
using System.Globalization;
using System.Net.Http;
using System.Text;

namespace HardwareMonitor.Bridge;

public sealed class HourForecast
{
    public string Time = "";
    public double TempC;
    public int Code;
    public double PrecipProb;
}

public sealed class DayForecast
{
    public string Date = "";
    public int Code;
    public double MinC;
    public double MaxC;
}

public sealed class WeatherInfo
{
    public bool Valid;
    public double TempC;
    public int Code;
    public bool Day = true;
    public string City = "";
    public double FeelsC = double.NaN;
    public double Humidity = double.NaN;
    public double WindKmh = double.NaN;
    public double PrecipMm = double.NaN;
    public double PressureHpa = double.NaN;
    public List<HourForecast> Hours = new();
    public List<DayForecast> Days = new();

    public WeatherInfo Clone() => new()
    {
        Valid = Valid,
        TempC = TempC,
        Code = Code,
        Day = Day,
        City = City,
        FeelsC = FeelsC,
        Humidity = Humidity,
        WindKmh = WindKmh,
        PrecipMm = PrecipMm,
        PressureHpa = PressureHpa,
        Hours = new List<HourForecast>(Hours),
        Days = new List<DayForecast>(Days),
    };
}

public sealed class WeatherMonitor
{
    private static readonly HttpClient Http = CreateClient();

    private readonly object _gate = new();
    private WeatherInfo _current = new();
    private volatile bool _running;
    private int _generation;
    private Thread _thread;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "HardwareMonitorBridge/1.0");
        return c;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_running) return;
            _running = true;
            int gen = ++_generation;
            _thread = new Thread(() => WeatherLoop(gen)) { IsBackground = true, Name = "hwmon-weather" };
            _thread.Start();
        }
    }

    public void Stop()
    {
        _running = false;
        Thread t;
        lock (_gate)
        {
            _generation++;
            t = _thread;
            _thread = null;
        }
        if (t != null && t.IsAlive) t.Join(100);
    }

    public WeatherInfo Current()
    {
        lock (_gate) return _current.Clone();
    }

    private void SetCurrent(WeatherInfo info)
    {
        lock (_gate) _current = info;
    }

    private bool IsRunning(int gen) => _running && gen == Volatile.Read(ref _generation);

    private void WeatherLoop(int gen)
    {
        double lat = double.NaN;
        double lon = double.NaN;
        string city = "";
        DateTime? locatedAt = null;
        while (IsRunning(gen))
        {
            bool needLocate = double.IsNaN(lat) || locatedAt == null || (DateTime.UtcNow - locatedAt.Value) > TimeSpan.FromHours(6);
            if (needLocate)
            {
                var loc = Locate();
                if (loc.HasValue)
                {
                    lat = loc.Value.Lat;
                    lon = loc.Value.Lon;
                    city = loc.Value.City;
                }
                locatedAt = DateTime.UtcNow;
            }
            if (!double.IsNaN(lat) && !double.IsNaN(lon))
            {
                var info = FetchWeather(lat, lon, city);
                if (info != null) SetCurrent(info);
            }
            // Sleep 10 minutes in 100 ms slices so Stop() is answered quickly.
            for (int i = 0; i < 6000; i++)
            {
                if (!IsRunning(gen)) return;
                Thread.Sleep(100);
            }
        }
    }

    /// Fetches a URL as text. If https fails, it retries the same address over plain http.
    private static string GetText(string url)
    {
        string text = TryGet(url);
        if (!string.IsNullOrEmpty(text)) return text;
        const string https = "https://";
        if (url.StartsWith(https, StringComparison.Ordinal))
        {
            text = TryGet("http://" + url[https.Length..]);
            if (!string.IsNullOrEmpty(text)) return text;
        }
        return null;
    }

    private static string TryGet(string url)
    {
        try
        {
            using var resp = Http.GetAsync(url).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) return null;
            string text = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return string.IsNullOrEmpty(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    private static (double Lat, double Lon, string City)? Locate()
    {
        string text = GetText("https://ipwho.is/");
        if (text != null && FindBoolTrue(text, "success"))
        {
            double? lat = FindNumberAfter(text, "latitude");
            double? lon = FindNumberAfter(text, "longitude");
            if (lat.HasValue && lon.HasValue && IsValidCoord(lat.Value, lon.Value))
                return (lat.Value, lon.Value, FindStringAfter(text, "city") ?? "");
        }
        text = GetText("http://ip-api.com/json/?fields=status,lat,lon,city");
        if (text != null && text.ToLowerInvariant().Contains("\"success\""))
        {
            double? lat = FindNumberAfter(text, "lat");
            double? lon = FindNumberAfter(text, "lon");
            if (lat.HasValue && lon.HasValue && IsValidCoord(lat.Value, lon.Value))
                return (lat.Value, lon.Value, FindStringAfter(text, "city") ?? "");
        }
        return null;
    }

    private static bool IsValidCoord(double lat, double lon) =>
        double.IsFinite(lat) && double.IsFinite(lon) && lat >= -90.0 && lat <= 90.0 && lon >= -180.0 && lon <= 180.0;

    private static WeatherInfo FetchWeather(double lat, double lon, string city)
    {
        string url = string.Format(
            CultureInfo.InvariantCulture,
            "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}" +
            "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,precipitation,weather_code,surface_pressure,wind_speed_10m" +
            "&hourly=temperature_2m,weather_code,precipitation_probability" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min" +
            "&forecast_days=4&timezone=auto",
            lat,
            lon);
        string text = GetText(url);
        if (text == null) return null;
        string currentBlock = Block(text, "\"current\":", "\"hourly_units\":") ?? text;
        double? tempOpt = FindNumberAfter(currentBlock, "temperature_2m");
        if (!tempOpt.HasValue) return null;
        double? codeOpt = FindNumberAfter(currentBlock, "weather_code");
        if (!codeOpt.HasValue) return null;
        double temp = tempOpt.Value;
        int code = (int)codeOpt.Value;

        var info = new WeatherInfo
        {
            Valid = true,
            TempC = temp,
            Code = code,
            City = city,
        };
        double? isDay = FindNumberAfter(currentBlock, "is_day");
        info.Day = isDay.HasValue ? ((int)isDay.Value) != 0 : true;
        info.FeelsC = FindNumberAfter(currentBlock, "apparent_temperature") ?? double.NaN;
        info.Humidity = FindNumberAfter(currentBlock, "relative_humidity_2m") ?? double.NaN;
        info.WindKmh = FindNumberAfter(currentBlock, "wind_speed_10m") ?? double.NaN;
        info.PrecipMm = FindNumberAfter(currentBlock, "precipitation") ?? double.NaN;
        info.PressureHpa = FindNumberAfter(currentBlock, "surface_pressure") ?? double.NaN;

        long offsetSec = 0;
        double? offOpt = FindNumberAfter(text, "utc_offset_seconds");
        if (offOpt.HasValue) offsetSec = (long)offOpt.Value;
        DateTime localNow;
        try
        {
            localNow = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + offsetSec).UtcDateTime;
        }
        catch
        {
            localNow = DateTime.UtcNow;
        }
        string curHour = localNow.ToString("yyyy-MM-ddTHH:00", CultureInfo.InvariantCulture);

        string hourly = Block(text, "\"hourly\":", "\"daily_units\":");
        if (hourly != null)
        {
            string timesBody = ArrayBody(hourly, "time");
            var hTimes = timesBody != null ? ExtractIsoTimes(timesBody) : new List<string>();
            var hTemps = SplitCsv(ArrayBody(hourly, "temperature_2m") ?? "");
            var hCodes = SplitCsv(ArrayBody(hourly, "weather_code") ?? "");
            var hProbs = SplitCsv(ArrayBody(hourly, "precipitation_probability") ?? "");
            int startIdx = 0;
            for (int i = 0; i < hTimes.Count; i++)
            {
                if (string.CompareOrdinal(hTimes[i], curHour) >= 0)
                {
                    startIdx = i;
                    break;
                }
            }
            int count = Math.Min(Math.Min(hTimes.Count, hTemps.Count), hCodes.Count);
            int added = 0;
            for (int i = startIdx; i < count; i++)
            {
                if (added >= 12) break;
                double tv = ParseDouble(hTemps[i]);
                if (!int.TryParse(hCodes[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cv)) continue;
                if (double.IsNaN(tv)) continue;
                string t = hTimes[i];
                string time = t.Length >= 16 ? t.Substring(11, 5) : t;
                double prob = i < hProbs.Count ? ParseDouble(hProbs[i]) : double.NaN;
                info.Hours.Add(new HourForecast { Time = time, TempC = tv, Code = cv, PrecipProb = prob });
                added++;
            }
        }

        string daily = Block(text, "\"daily\":", null);
        if (daily != null)
        {
            string timesBody = ArrayBody(daily, "time");
            var dTimes = timesBody != null ? ExtractIsoDates(timesBody) : new List<string>();
            var dCodes = SplitCsv(ArrayBody(daily, "weather_code") ?? "");
            var dMax = SplitCsv(ArrayBody(daily, "temperature_2m_max") ?? "");
            var dMin = SplitCsv(ArrayBody(daily, "temperature_2m_min") ?? "");
            int dn = Math.Min(Math.Min(dTimes.Count, dCodes.Count), Math.Min(dMax.Count, dMin.Count));
            for (int i = 0; i < dn; i++)
            {
                if (info.Days.Count >= 4) break;
                if (!int.TryParse(dCodes[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cv)) continue;
                double mx = ParseDouble(dMax[i]);
                double mn = ParseDouble(dMin[i]);
                if (double.IsNaN(mx) || double.IsNaN(mn)) continue;
                info.Days.Add(new DayForecast { Date = dTimes[i], Code = cv, MinC = mn, MaxC = mx });
            }
        }

        return info;
    }

    // ── Small JSON text helpers (same approach as weather.rs) ───────────────────────────

    private static string Block(string text, string startMarker, string endMarker)
    {
        int idx = text.IndexOf(startMarker, StringComparison.Ordinal);
        if (idx < 0) return null;
        int start = idx + startMarker.Length;
        int end = text.Length;
        if (endMarker != null)
        {
            int rel = text.IndexOf(endMarker, start, StringComparison.Ordinal);
            if (rel >= 0) end = rel;
        }
        return text.Substring(start, end - start);
    }

    /// Reads the value directly after `"key":` as a number. Returns null for missing keys,
    /// non-numeric values (null/string) and malformed input.
    private static double? FindNumberAfter(string text, string key)
    {
        string needle = "\"" + key + "\"";
        int from = 0;
        while (from <= text.Length)
        {
            int pos = text.IndexOf(needle, from, StringComparison.Ordinal);
            if (pos < 0) return null;
            int i = pos + needle.Length;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length || text[i] != ':')
            {
                from = i;
                continue;
            }
            i++;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            int start = i;
            if (i < text.Length && (text[i] == '-' || text[i] == '+')) i++;
            while (i < text.Length)
            {
                char c = text[i];
                if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '-' || c == '+') i++;
                else break;
            }
            if (i == start) return null;
            string tok = text.Substring(start, i - start);
            if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return v;
            return null;
        }
        return null;
    }

    private static bool FindBoolTrue(string text, string key)
    {
        string needle = "\"" + key + "\"";
        int pos = text.IndexOf(needle, StringComparison.Ordinal);
        if (pos < 0) return false;
        string rest = text[(pos + needle.Length)..].TrimStart();
        if (rest.StartsWith(':'))
        {
            return rest[1..].TrimStart().StartsWith("true", StringComparison.Ordinal);
        }
        return false;
    }

    private static string FindStringAfter(string text, string key)
    {
        string needle = "\"" + key + "\"";
        int pos = text.IndexOf(needle, StringComparison.Ordinal);
        if (pos < 0) return null;
        int i = pos + needle.Length;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length || text[i] != ':') return null;
        i++;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length || text[i] != '"') return null;
        i++;
        var sb = new StringBuilder();
        bool esc = false;
        for (; i < text.Length; i++)
        {
            char ch = text[i];
            if (esc)
            {
                switch (ch)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'u': break; // not needed for city names
                    default: sb.Append(ch); break;
                }
                esc = false;
                continue;
            }
            if (ch == '\\') esc = true;
            else if (ch == '"') break;
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// Finds `"key" : [ ... ]` and returns the text between the brackets.
    private static string ArrayBody(string block, string key)
    {
        string needle = "\"" + key + "\"";
        int from = 0;
        while (from <= block.Length)
        {
            int pos = block.IndexOf(needle, from, StringComparison.Ordinal);
            if (pos < 0) return null;
            int i = pos + needle.Length;
            while (i < block.Length && char.IsWhiteSpace(block[i])) i++;
            if (i < block.Length && block[i] == ':')
            {
                i++;
                while (i < block.Length && char.IsWhiteSpace(block[i])) i++;
                if (i < block.Length && block[i] == '[')
                {
                    int start = i + 1;
                    int rel = block.IndexOf(']', start);
                    if (rel >= 0) return block.Substring(start, rel - start);
                    return null;
                }
            }
            from = i;
        }
        return null;
    }

    private static List<string> SplitCsv(string body)
    {
        var outList = new List<string>();
        if (string.IsNullOrEmpty(body)) return outList;
        foreach (string p in body.Split(',')) outList.Add(p.Trim());
        return outList;
    }

    private static double ParseDouble(string s)
    {
        s = s.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return v;
        return double.NaN;
    }

    private static List<string> QuotedStrings(string body)
    {
        var outList = new List<string>();
        int i = 0;
        while (i < body.Length)
        {
            if (body[i] == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < body.Length)
                {
                    char d = body[i++];
                    if (d == '"') break;
                    sb.Append(d);
                }
                outList.Add(sb.ToString());
            }
            else
            {
                i++;
            }
        }
        return outList;
    }

    private static bool DigitsAt(string s, int start, int len)
    {
        if (start + len > s.Length) return false;
        for (int i = start; i < start + len; i++)
        {
            char c = s[i];
            if (c < '0' || c > '9') return false;
        }
        return true;
    }

    private static bool IsIsoTime(string s)
    {
        return s.Length >= 16
            && DigitsAt(s, 0, 4)
            && s[4] == '-'
            && DigitsAt(s, 5, 2)
            && s[7] == '-'
            && DigitsAt(s, 8, 2)
            && s[10] == 'T'
            && DigitsAt(s, 11, 2)
            && s[13] == ':'
            && DigitsAt(s, 14, 2);
    }

    private static bool IsIsoDate(string s)
    {
        return s.Length >= 10
            && DigitsAt(s, 0, 4)
            && s[4] == '-'
            && DigitsAt(s, 5, 2)
            && s[7] == '-'
            && DigitsAt(s, 8, 2);
    }

    private static List<string> ExtractIsoTimes(string body)
    {
        var res = new List<string>();
        foreach (string s in QuotedStrings(body))
        {
            if (IsIsoTime(s)) res.Add(s[..16]);
        }
        return res;
    }

    private static List<string> ExtractIsoDates(string body)
    {
        var res = new List<string>();
        foreach (string s in QuotedStrings(body))
        {
            if (IsIsoDate(s)) res.Add(s[..10]);
        }
        return res;
    }
}
