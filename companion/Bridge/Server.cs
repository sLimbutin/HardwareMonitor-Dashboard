// Embedded HTTP + UDP discovery server and layout relay (port of bridge/server.rs).

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HardwareMonitor.Bridge;

public sealed class Snapshot
{
    public long Ts;
    public bool Ok;
    public string Error = "";
    public int Count;
    public byte[] Plain = Array.Empty<byte>();
    public string Game = "";
    public bool RtssRunning;
    private byte[] _gzip;
    private int _gzipState;

    /// <summary>Gzip body built on first use, so snapshots that nobody downloads stay cheap.</summary>
    public byte[] GzipBody()
    {
        if (Plain == null || Plain.Length <= 400) return null;
        if (_gzipState == 2) return _gzip;
        lock (this)
        {
            if (_gzipState == 2) return _gzip;
            _gzip = BridgeServer.GzipBytes(Plain);
            _gzipState = 2;
            return _gzip;
        }
    }
}

public sealed class LayoutSnapshotInfo
{
    public string Id = "";
    public long Time;
    public string Source = "";
}

public sealed class BridgeServer
{
    public const int DiscoveryPort = 48765;
    public const int MaxLayoutSnapshots = 10;

    private sealed class LayoutState
    {
        public string TabletLayoutJson = "";
        public string PendingPushJson = "";
        public string PendingPushId = "";
        public long Rev = 1;
    }

    private sealed class EngineStatus
    {
        public string Native = "starting";
        public string Pawnio = "PawnIO: not installed";
        public string Fps = "FPS: not checked";
        public RtssSample Rtss = new();
        public string Game = "";
        public string Lang = "en-US";
    }

    private readonly object _snapLock = new();
    private Snapshot _snap = EmptySnapshot();
    private readonly object _slowLock = new();
    private Sink _slowSink = new();
    private readonly object _procsLock = new();
    private TopProcessSnapshot _procs = new();
    private volatile bool _providerReady;
    private readonly object _streamLock = new();
    private int _streamClients;
    private const int MaxStreamClients = 8;
    private readonly object _layoutLock = new();
    private readonly LayoutState _layout = new();
    private readonly object _snapshotLock = new();
    private readonly object _hiddenLock = new();
    private readonly HashSet<string> _hidden = new();
    private readonly object _catalogLock = new();
    private List<SensorEntry> _catalog = new();
    private readonly object _serverErrorLock = new();
    private string _serverError = "";
    private readonly object _engineErrorLock = new();
    private string _engineError = "Starting the sensor engine...";
    private readonly object _statusLock = new();
    private readonly EngineStatus _status = new();
    private readonly WeatherMonitor _weather = new();
    private readonly object _deviceLock = new();
    private string _deviceJson = "";
    private readonly object _keyLock = new();
    private volatile string _accessKey = "";
    private readonly string _dataDir;
    private readonly bool _demo;
    private readonly Func<ISensorProvider> _providerFactory;
    private volatile ISensorProvider _provider;
    public string DemoGame = "";
    private volatile string _wallpaperPath = "";

    /// <summary>Optional HTML page served at GET / (used by the Linux companion web dashboard).</summary>
    public string WebUiHtml { get; set; } = "";

    /// <summary>Path to the shared wallpaper JPEG that tablets fetch through /api/v1/wallpaper.</summary>
    public string WallpaperPath { get => _wallpaperPath; set => _wallpaperPath = value ?? ""; }

    private string WallpaperVersion()
    {
        try
        {
            string p = _wallpaperPath;
            if (string.IsNullOrEmpty(p) || !File.Exists(p)) return "";
            var fi = new FileInfo(p);
            return fi.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + fi.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch { return ""; }
    }
    private volatile int _port = 8765;
    private volatile bool _running;
    private TcpListener _listener;
    private UdpClient _discovery;
    private readonly List<Thread> _threads = new();
    private readonly object _threadLock = new();

    private static Snapshot EmptySnapshot() => new()
    {
        Ts = Model.UnixMs(),
        Ok = false,
        Error = "Starting the sensor engine...",
        Count = 0,
        Plain = Encoding.UTF8.GetBytes("{\"v\":1,\"ok\":false,\"sensors\":[]}"),
        Game = "",
        RtssRunning = false,
    };

    public static string BridgeDataDirDefault()
    {
        if (OperatingSystem.IsWindows())
        {
            string d = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(d)) return Path.Combine(d, "HardwareMonitorBridge");
            return "HardwareMonitorBridge";
        }
        string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrEmpty(xdg)) return Path.Combine(xdg, "HardwareMonitorBridge");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home)) return Path.Combine(home, ".local", "share", "HardwareMonitorBridge");
        return "HardwareMonitorBridge";
    }

    public BridgeServer(string dataDir, bool demo, Func<ISensorProvider> providerFactory = null)
    {
        _dataDir = dataDir;
        _demo = demo;
        _providerFactory = providerFactory ?? SensorProviderFactory.Create;
        try { Directory.CreateDirectory(dataDir); } catch { }
        try
        {
            string lp = Path.Combine(dataDir, "tablet-layout.json");
            if (File.Exists(lp)) _layout.TabletLayoutJson = File.ReadAllText(lp);
        }
        catch { }
        try
        {
            string hp = Path.Combine(dataDir, "hidden-sensors.json");
            if (File.Exists(hp))
            {
                JsonNode n = JsonNode.Parse(File.ReadAllText(hp));
                if (n is JsonArray arr)
                {
                    foreach (JsonNode v in arr)
                    {
                        if (v is JsonValue jv && jv.TryGetValue<string>(out string s))
                        {
                            string id = (s ?? "").Trim();
                            if (id.Length > 0) _hidden.Add(id);
                        }
                    }
                }
            }
        }
        catch { }
        try
        {
            string dp = Path.Combine(dataDir, "device.json");
            if (File.Exists(dp))
            {
                string t = File.ReadAllText(dp).Trim();
                if (t.StartsWith("{") && JsonNode.Parse(t) is JsonObject) _deviceJson = t;
            }
        }
        catch { }
        try
        {
            string kp = Path.Combine(dataDir, "access-key.txt");
            if (File.Exists(kp)) _accessKey = File.ReadAllText(kp).Trim();
        }
        catch { }
    }

    /// <summary>Optional key required from non-local devices. Empty means open LAN access.</summary>
    public string AccessKey { get { lock (_keyLock) return _accessKey; } }

    public void SetAccessKey(string key)
    {
        key = (key ?? "").Trim();
        if (key.Length > 128) key = key.Substring(0, 128);
        lock (_keyLock) _accessKey = key;
        try
        {
            Directory.CreateDirectory(_dataDir);
            string p = Path.Combine(_dataDir, "access-key.txt");
            if (key.Length == 0) { if (File.Exists(p)) File.Delete(p); }
            else File.WriteAllText(p, key);
        }
        catch { }
    }

    /// <summary>Re-reads bridge-side data files after a backup restore.</summary>
    public void ReloadFromDisk()
    {
        try
        {
            string lp = Path.Combine(_dataDir, "tablet-layout.json");
            if (File.Exists(lp))
            {
                string t = File.ReadAllText(lp).Trim();
                if (t.StartsWith("{", StringComparison.Ordinal))
                {
                    lock (_layoutLock)
                    {
                        _layout.TabletLayoutJson = t;
                        _layout.PendingPushJson = "";
                        _layout.PendingPushId = "";
                        _layout.Rev++;
                    }
                }
            }
        }
        catch { }
        try
        {
            string hp = Path.Combine(_dataDir, "hidden-sensors.json");
            var ids = new List<string>();
            if (File.Exists(hp))
            {
                JsonNode n = JsonNode.Parse(File.ReadAllText(hp));
                if (n is JsonArray arr)
                {
                    foreach (JsonNode v in arr)
                    {
                        if (v is JsonValue jv && jv.TryGetValue<string>(out string s) && !string.IsNullOrWhiteSpace(s)) ids.Add(s);
                    }
                }
            }
            SetHiddenSensors(ids);
        }
        catch { }
        try
        {
            string kp = Path.Combine(_dataDir, "access-key.txt");
            string k = File.Exists(kp) ? File.ReadAllText(kp).Trim() : "";
            lock (_keyLock) _accessKey = k;
        }
        catch { }
    }

    public bool Running => _running;
    public int Port => _port;
    public string DataDir => _dataDir;
    public string ServerError { get { lock (_serverErrorLock) return _serverError; } }
    public string EngineError { get { lock (_engineErrorLock) return _engineError; } }
    public string NativeStatus { get { lock (_statusLock) return _status.Native; } }
    public string PawnioStatus { get { lock (_statusLock) return _status.Pawnio; } }
    public string FpsStatus { get { lock (_statusLock) return _status.Fps; } }
    public int HiddenCount { get { lock (_hiddenLock) return _hidden.Count; } }

    public HashSet<string> HiddenSensorsCopy()
    {
        lock (_hiddenLock) return new HashSet<string>(_hidden);
    }

    public void SetHiddenSensors(IEnumerable<string> ids)
    {
        var list = new List<string>();
        var seen = new HashSet<string>();
        foreach (string raw in ids)
        {
            string id = (raw ?? "").Trim();
            if (id.Length > 0 && seen.Add(id)) list.Add(id);
        }
        list.Sort(StringComparer.Ordinal);
        lock (_hiddenLock)
        {
            _hidden.Clear();
            foreach (string s in list) _hidden.Add(s);
        }
        try
        {
            Directory.CreateDirectory(_dataDir);
            File.WriteAllText(Path.Combine(_dataDir, "hidden-sensors.json"), JsonSerializer.Serialize(list));
        }
        catch { }
    }

    public List<SensorEntry> SensorCatalogCopy()
    {
        lock (_catalogLock) return new List<SensorEntry>(_catalog);
    }

    public int SensorCount
    {
        get { lock (_catalogLock) return _catalog.Count; }
    }

    public int HiddenSensorCount
    {
        get { lock (_hiddenLock) return _hidden.Count; }
    }

    public Snapshot Current()
    {
        lock (_snapLock)
        {
            Snapshot s = _snap;
            return new Snapshot
            {
                Ts = s.Ts, Ok = s.Ok, Error = s.Error, Count = s.Count,
                Plain = s.Plain, Game = s.Game, RtssRunning = s.RtssRunning,
            };
        }
    }

    public bool Start(int port)
    {
        if (_running) return true;
        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
        }
        catch (Exception e)
        {
            lock (_serverErrorLock) _serverError = $"Cannot use port {port}. Pick another port. ({e.Message})";
            return false;
        }
        lock (_serverErrorLock) _serverError = "";
        _listener = listener;
        _port = port;
        _running = true;
        _providerReady = false;
        try { _weather.Start(); } catch { }

        lock (_threadLock)
        {
            _threads.Clear();
            var tAccept = new Thread(AcceptLoop) { IsBackground = true, Name = "hwm-accept" };
            var tRefresh = new Thread(RefreshLoop) { IsBackground = true, Name = "hwm-sensors" };
            var tSlow = new Thread(SlowLoop) { IsBackground = true, Name = "hwm-slow" };
            var tDiscover = new Thread(DiscoveryLoop) { IsBackground = true, Name = "hwm-discover" };
            _threads.Add(tAccept);
            _threads.Add(tRefresh);
            _threads.Add(tSlow);
            _threads.Add(tDiscover);
            tAccept.Start();
            tRefresh.Start();
            tSlow.Start();
            tDiscover.Start();
        }
        return true;
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        lock (_snapLock) Monitor.PulseAll(_snapLock);
        try { _weather.Stop(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _discovery?.Close(); } catch { }
        List<Thread> threads;
        lock (_threadLock)
        {
            threads = new List<Thread>(_threads);
            _threads.Clear();
        }
        foreach (Thread t in threads)
        {
            try { if (t != Thread.CurrentThread) t.Join(2500); } catch { }
        }
        ISensorProvider provider = _provider;
        _provider = null;
        try { provider?.Dispose(); } catch { }
    }

    public string StatusText() => StatusTextOf(Current());
    public string ErrorText() => ErrorTextOf();
    public string RootText() => RootTextOf(Current());

    /// <summary>Replaces the current layout state (used by the Linux companion).</summary>
    public bool ImportLayout(string layoutJson)
    {
        var r = HandleStateUpload(layoutJson, true, "import");
        return r.ok;
    }

    /// <summary>Stores a default layout when no layout has been saved yet.</summary>
    public void SeedLayoutIfEmpty(string layoutJson)
    {
        if (string.IsNullOrWhiteSpace(layoutJson)) return;
        lock (_layoutLock)
        {
            if (!string.IsNullOrEmpty(_layout.TabletLayoutJson)) return;
        }
        HandleStateUpload(layoutJson);
    }

    private string ErrorTextOf()
    {
        string se = ServerError;
        if (!string.IsNullOrEmpty(se)) return se;
        Snapshot s = Current();
        if (!string.IsNullOrEmpty(s.Error)) return s.Error;
        return EngineError;
    }

    private static string Round1Txt(double v)
    {
        double r = Math.Round(v * 10.0, MidpointRounding.AwayFromZero) / 10.0;
        if (r == Math.Truncate(r)) return ((long)r).ToString();
        return r.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private string StatusTextOf(Snapshot s)
    {
        string pendingId;
        long rev;
        lock (_layoutLock)
        {
            pendingId = _layout.PendingPushId;
            rev = _layout.Rev;
        }
        _ = rev;
        string native, pawnio, lang, game;
        RtssSample rtss;
        lock (_statusLock)
        {
            native = _status.Native;
            pawnio = _status.Pawnio;
            lang = _status.Lang;
            game = _status.Game;
            rtss = _status.Rtss.Clone();
        }
        WeatherInfo wi = _weather.Current();
        string rtssTxt = !rtss.RtssRunning ? "not running"
            : rtss.Active ? $"{rtss.App} {Round1Txt(rtss.Fps)} fps"
            : "waiting for a game";
        string weatherTxt = wi.Valid ? $"{Round1Txt(wi.TempC)}C code={wi.Code}" : "not ready";
        string pawnioShort = pawnio.StartsWith("PawnIO ") ? pawnio.Substring(7) : pawnio;
        if (pawnioShort.StartsWith("PawnIO: ")) pawnioShort = pawnioShort.Substring(8);
        int hiddenCount = HiddenCount;
        return $"layout_push={(string.IsNullOrEmpty(pendingId) ? "none" : pendingId)}\n" +
               $"running={(_running ? "true" : "false")}\n" +
               $"port={_port}\n" +
               $"ok={(s.Ok ? "true" : "false")}\n" +
               $"sensors={s.Count}\n" +
               $"hidden_sensors={hiddenCount}\n" +
               $"native={native}\n" +
               $"pawnio={pawnioShort}\n" +
               $"rtss={rtssTxt}\n" +
               $"game={game}\n" +
               $"lang={lang}\n" +
               $"weather={weatherTxt}\n" +
               $"error={ErrorTextOf()}\n";
    }

    private string RootTextOf(Snapshot s)
    {
        string native, pawnio, fps;
        lock (_statusLock)
        {
            native = _status.Native;
            pawnio = _status.Pawnio;
            fps = _status.Fps;
        }
        string err = ErrorTextOf();
        return "Hardware Monitor Companion\r\n" +
               $"Sensors: {s.Count}\r\n" +
               $"Hidden sensors: {HiddenCount}\r\n" +
               $"Ready: {(s.Ok ? "yes" : "no")}\r\n" +
               native + "\r\n" +
               pawnio + "\r\n" +
               fps + (err.Length > 0 ? "\r\nProblem: " + err : "") + "\r\n" +
               $"Tablet app address: {PrimaryIp()}:{_port}\r\n";
    }

    public static string PrimaryIp()
    {
        List<string> ips = LocalIpv4();
        return ips.Count == 0 ? "127.0.0.1" : ips[0];
    }

    public static List<string> LocalIpv4()
    {
        var outp = new List<string>();
        foreach (string target in new[] { "8.8.8.8:80", "192.168.1.1:80" })
        {
            try
            {
                using var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.Connect(target, 80);
                if (sock.LocalEndPoint is IPEndPoint ep)
                {
                    string ip = ep.Address.ToString();
                    if (ip != "0.0.0.0" && !outp.Contains(ip)) outp.Add(ip);
                }
            }
            catch { }
        }
        return outp;
    }

    // ── Loops ────────────────────────────────────────────────────────────────

    private void AcceptLoop()
    {
        while (_running)
        {
            try
            {
                TcpClient client = _listener.AcceptTcpClient();
                // Short-lived clients: a pooled worker avoids one OS thread per request burst.
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    bool handedOff = false;
                    try { handedOff = HandleClient(client); } catch { }
                    if (!handedOff) { try { client.Close(); } catch { } }
                });
            }
            catch
            {
                if (!_running) break;
                Thread.Sleep(50);
            }
        }
    }

    private void DiscoveryLoop()
    {
        try
        {
            _discovery = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            _discovery.Client.ReceiveTimeout = 400;
        }
        catch { return; }
        string host = Environment.MachineName ?? "";
        while (_running)
        {
            try
            {
                IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                byte[] buf = _discovery.Receive(ref from);
                string msg = Encoding.UTF8.GetString(buf);
                if (msg.Trim() != "HWMON_BRIDGE_DISCOVER") continue;
                string reply = "{\"app\":\"HardwareMonitorBridge\",\"port\":" + _port + ",\"host\":\"" + JsonEscape(host) + "\"}";
                byte[] data = Encoding.UTF8.GetBytes(reply);
                try { _discovery.Send(data, data.Length, from); } catch { }
            }
            catch (SocketException se)
            {
                if (se.SocketErrorCode == SocketError.TimedOut || se.SocketErrorCode == SocketError.WouldBlock) continue;
                if (!_running) break;
                Thread.Sleep(50);
            }
            catch
            {
                if (!_running) break;
                Thread.Sleep(50);
            }
        }
    }

    // Fast sensor loop. HWMON_REFRESH_MS overrides the interval (250-10000 ms); default 250 ms (4 Hz).
    // 250 ms is the measured floor: 4 Hz keeps CPU use low and stays smooth; faster adds cost without visible gain.
    // Heavy or blocking work (top processes, drive/SMART scans, DIMM PMIC, AMD RAID, status text) runs on SlowLoop.
    private const long DefaultSensorIntervalMs = 250;
    private const long MinSensorIntervalMs = 250;
    private const long MaxSensorIntervalMs = 10000;

    private static long RefreshIntervalMs()
    {
        string raw = (Environment.GetEnvironmentVariable("HWMON_REFRESH_MS") ?? "").Trim();
        if (long.TryParse(raw, out long v) && v >= MinSensorIntervalMs && v <= MaxSensorIntervalMs) return v;
        return DefaultSensorIntervalMs;
    }

    private void RefreshLoop()
    {
        ISensorProvider provider = null;
        try { provider = _providerFactory != null ? _providerFactory() : null; } catch { provider = null; }
        _provider = provider;
        _providerReady = true;
        long intervalMs = RefreshIntervalMs();
        PreciseTimer timer = PreciseTimer.Create();
        while (_running)
        {
            long t0 = Environment.TickCount64;
            var sink = new Sink();
            bool ok;
            if (_demo)
            {
                AddDemoSensors(sink);
                ok = true;
                lock (_engineErrorLock) _engineError = "";
            }
            else if (provider != null)
            {
                ok = provider.Read(sink);
                lock (_engineErrorLock) _engineError = provider.EngineError ?? "";
            }
            else
            {
                ok = false;
                lock (_engineErrorLock) _engineError = "Sensor provider unavailable";
            }
            if (!_demo)
            {
                // Append the slow rows (DIMM PMIC, AMD RAID) from the last SlowLoop pass.
                Sink slow;
                lock (_slowLock) slow = _slowSink;
                for (int i = 0; i < slow.Entries.Count; i++)
                {
                    sink.Entries.Add(slow.Entries[i]);
                    sink.Values.Add(i < slow.Values.Count ? slow.Values[i] : 0.0);
                }
            }
            lock (_catalogLock)
            {
                _catalog.Clear();
                _catalog.AddRange(sink.Entries);
            }
            HashSet<string> hidden = HiddenSensorsCopy();
            if (hidden.Count > 0)
            {
                for (int i = sink.Entries.Count - 1; i >= 0; i--)
                {
                    if (hidden.Contains(sink.Entries[i].Id))
                    {
                        sink.Entries.RemoveAt(i);
                        if (i < sink.Values.Count) sink.Values.RemoveAt(i);
                    }
                }
            }
            RtssSample rtss = provider != null ? (provider.Rtss() ?? new RtssSample()) : new RtssSample();
            string game = _demo || provider == null
                ? (!string.IsNullOrEmpty(DemoGame) ? DemoGame : (Environment.GetEnvironmentVariable("HWMON_DEMO_GAME") ?? ""))
                : provider.ActiveGame();
            string lang = Locale.PcLocaleName();
            WeatherInfo weather = _weather.Current();
            lock (_statusLock)
            {
                _status.Rtss = rtss.Clone();
                _status.Game = game ?? "";
                _status.Lang = lang;
            }
            string err = ok ? "" : EngineError;
            TopProcessSnapshot procs;
            if (_demo) procs = TopProcessSnapshot.Demo();
            else lock (_procsLock) procs = _procs;
            Snapshot snap = BuildSnapshot(sink.Entries, sink.Values, ok, err, game, lang, weather, rtss, procs);
            lock (_snapLock)
            {
                _snap = snap;
                Monitor.PulseAll(_snapLock);
            }
            long elapsed = Environment.TickCount64 - t0;
            long wait = Math.Max(intervalMs - elapsed, 20);
            long end = Environment.TickCount64 + wait;
            while (_running)
            {
                long left = end - Environment.TickCount64;
                if (left <= 0) break;
                timer.Wait((int)Math.Min(left, 100));
            }
        }
        timer.Dispose();
    }

    // Slow loop (1 s): top processes, drive/SMART scans, DIMM PMIC and AMD RAID rows, and status text.
    private void SlowLoop()
    {
        while (_running && !_providerReady) Thread.Sleep(10);
        long intervalMs = Math.Max(1000, RefreshIntervalMs());
        PreciseTimer timer = PreciseTimer.Create();
        long nextDue = 0;
        try
        {
            while (_running)
            {
                long now = Environment.TickCount64;
                if (now >= nextDue)
                {
                    nextDue = now + intervalMs;
                    ISensorProvider provider = _provider;
                    var slow = new Sink();
                    TopProcessSnapshot procs = null;
                    if (!_demo && provider != null)
                    {
                        try { provider.ReadSlow(slow); } catch { }
                        try { procs = provider.ReadTopProcesses(); } catch { procs = null; }
                    }
                    lock (_slowLock) _slowSink = slow;
                    if (procs != null) lock (_procsLock) _procs = procs;
                    string native = provider != null ? provider.NativeStatus() : "Sensor provider unavailable";
                    string pawnio = provider != null ? provider.PawnioStatus() : "PawnIO: not installed";
                    string fps = provider != null ? provider.FpsStatus() : "FPS: not checked";
                    lock (_statusLock)
                    {
                        _status.Native = native ?? "";
                        _status.Pawnio = pawnio ?? "";
                        _status.Fps = fps ?? "";
                    }
                }
                long left = nextDue - Environment.TickCount64;
                if (left <= 0) continue;
                timer.Wait((int)Math.Min(left, 100));
            }
        }
        finally
        {
            timer.Dispose();
        }
    }

    // High-resolution relative wait for the refresh loops. Windows uses a high-resolution waitable
    // timer (no system-wide timer change); other platforms fall back to Thread.Sleep.
    private sealed class PreciseTimer : IDisposable
    {
        private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002;
        private const uint TIMER_ALL_ACCESS = 0x001F0003;

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr CreateWaitableTimerExW(IntPtr attrs, string name, uint flags, uint access);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completionRoutine, IntPtr arg, bool resume);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private IntPtr _handle;

        public static PreciseTimer Create()
        {
            var t = new PreciseTimer();
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    IntPtr h = CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
                    if (h != IntPtr.Zero) t._handle = h;
                }
                catch { }
            }
            return t;
        }

        public void Wait(int ms)
        {
            if (ms <= 0) return;
            if (_handle != IntPtr.Zero)
            {
                long due = -(long)ms * 10000L;
                if (SetWaitableTimer(_handle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                {
                    WaitForSingleObject(_handle, (uint)(ms + 1000));
                    return;
                }
            }
            Thread.Sleep(ms);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                try { CloseHandle(_handle); } catch { }
                _handle = IntPtr.Zero;
            }
        }
    }

    private static void AddDemoSensors(Sink sink)
    {
        string json = Environment.GetEnvironmentVariable("HWMON_DEMO_JSON");
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                string text = File.Exists(json) ? File.ReadAllText(json) : json;
                if (JsonNode.Parse(text) is JsonArray arr)
                {
                    foreach (JsonNode row in arr)
                    {
                        if (row is JsonArray a && a.Count >= 5)
                        {
                            string id = a[0]?.GetValue<string>() ?? "";
                            string group = a[1]?.GetValue<string>() ?? "";
                            string name = a[2]?.GetValue<string>() ?? "";
                            string unit = a[3]?.GetValue<string>() ?? "";
                            double val = 0;
                            try { val = a[4]?.GetValue<double>() ?? 0; } catch { }
                            if (id.Length > 0) sink.AddId(id, group, name, unit, val);
                        }
                    }
                    if (sink.Entries.Count > 0) return;
                }
            }
            catch { }
        }
        // Gently animated demo values so charts and gauges move.
        double t = Environment.TickCount64 / 1000.0;
        sink.AddId("demo_cpu_load", "CPU", "CPU Usage", "%", 32.0 + 20.0 * Math.Sin(t * 0.45) + 6.0 * Math.Sin(t * 1.7));
        sink.AddId("demo_cpu_temp", "CPU", "CPU Temperature", "°C", 54.0 + 7.0 * Math.Sin(t * 0.32 + 1.0));
        sink.AddId("demo_gpu_load", "GPU", "GPU Usage", "%", 46.0 + 28.0 * Math.Sin(t * 0.5 + 2.0) + 8.0 * Math.Sin(t * 1.3));
        sink.AddId("demo_gpu_temp", "GPU", "GPU Temperature", "°C", 62.0 + 9.0 * Math.Sin(t * 0.37 + 0.5));
        sink.AddId("demo_ram_used", "Memory", "Used Memory", "GB", 14.2 + 1.4 * Math.Sin(t * 0.21));
        sink.AddId("demo_disk_read", "Storage", "Disk Read", "KB/s", 240.0 + 180.0 * Math.Abs(Math.Sin(t * 0.6)));
        sink.AddId("demo_fan", "Fans", "CPU Fan", "RPM", 980.0 + 240.0 * Math.Sin(t * 0.4));
        sink.AddId("demo_fps", "RTSS", "FPS", "FPS", Math.Round(120.0 + 14.0 * Math.Sin(t * 0.9)));
    }

    // ── Snapshot JSON ────────────────────────────────────────────────────────

    private static void WriteNum(Utf8JsonWriter w, double v, int decimals)
    {
        if (!double.IsFinite(v)) { w.WriteNullValue(); return; }
        double m = Math.Pow(10, decimals);
        double r = Math.Round(v * m, MidpointRounding.AwayFromZero) / m;
        if (r == Math.Truncate(r) && Math.Abs(r) < 1e15) w.WriteNumberValue((long)r);
        else w.WriteNumberValue(r);
    }

    private static void WriteTopProcesses(Utf8JsonWriter w, string key, List<TopProcessItem> list)
    {
        w.WritePropertyName(key);
        w.WriteStartArray();
        if (list != null)
        {
            foreach (TopProcessItem item in list)
            {
                w.WriteStartArray();
                w.WriteStringValue(item.Name ?? "");
                WriteNum(w, item.Value, 2);
                w.WriteEndArray();
            }
        }
        w.WriteEndArray();
    }

    private static Snapshot BuildSnapshot(List<SensorEntry> entries, List<double> values, bool ok, string error,
        string game, string lang, WeatherInfo weather, RtssSample rtss, TopProcessSnapshot procs)
    {
        long ts = Model.UnixMs();
        byte[] plain;
        using (var ms = new MemoryStream(32768))
        {
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteNumber("v", 1);
                w.WriteNumber("ts", ts);
                w.WriteBoolean("ok", ok);
                if (!string.IsNullOrEmpty(error)) w.WriteString("error", error);
                w.WriteString("game", game ?? "");
                w.WriteString("lang", lang ?? "");
                if (weather != null && weather.Valid)
                {
                    w.WritePropertyName("weather");
                    w.WriteStartObject();
                    w.WritePropertyName("t"); WriteNum(w, weather.TempC, 2);
                    w.WriteNumber("c", weather.Code);
                    w.WriteNumber("d", weather.Day ? 1 : 0);
                    w.WriteString("city", weather.City ?? "");
                    if (double.IsFinite(weather.FeelsC)) { w.WritePropertyName("f"); WriteNum(w, weather.FeelsC, 2); }
                    if (double.IsFinite(weather.Humidity)) { w.WritePropertyName("h"); WriteNum(w, weather.Humidity, 1); }
                    if (double.IsFinite(weather.WindKmh)) { w.WritePropertyName("w"); WriteNum(w, weather.WindKmh, 1); }
                    if (double.IsFinite(weather.PrecipMm)) { w.WritePropertyName("pr"); WriteNum(w, weather.PrecipMm, 2); }
                    if (double.IsFinite(weather.PressureHpa)) { w.WritePropertyName("p"); WriteNum(w, weather.PressureHpa, 1); }
                    w.WritePropertyName("hours");
                    w.WriteStartArray();
                    foreach (HourForecast h in weather.Hours)
                    {
                        w.WriteStartArray();
                        w.WriteStringValue(h.Time ?? "");
                        WriteNum(w, h.TempC, 2);
                        w.WriteNumberValue(h.Code);
                        if (double.IsFinite(h.PrecipProb)) WriteNum(w, h.PrecipProb, 1); else w.WriteNumberValue(-1);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                    w.WritePropertyName("days");
                    w.WriteStartArray();
                    foreach (DayForecast d in weather.Days)
                    {
                        w.WriteStartArray();
                        w.WriteStringValue(d.Date ?? "");
                        w.WriteNumberValue(d.Code);
                        WriteNum(w, d.MinC, 2);
                        WriteNum(w, d.MaxC, 2);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                else
                {
                    w.WriteNull("weather");
                }
                int count = ok ? entries.Count : 0;
                w.WritePropertyName("sensors");
                w.WriteStartArray();
                for (int i = 0; i < count; i++)
                {
                    SensorEntry e = entries[i];
                    double val = i < values.Count ? values[i] : 0.0;
                    w.WriteStartArray();
                    w.WriteStringValue(e.Id ?? "");
                    w.WriteStringValue(e.Group ?? "");
                    w.WriteStringValue(e.Name ?? "");
                    w.WriteStringValue(e.Unit ?? "");
                    if (val == 0.0) w.WriteNumberValue(0); else WriteNum(w, val, 4);
                    w.WriteEndArray();
                }
                w.WriteEndArray();
                w.WritePropertyName("procs");
                w.WriteStartObject();
                WriteTopProcesses(w, "cpu", procs?.Cpu);
                WriteTopProcesses(w, "ram", procs?.Ram);
                WriteTopProcesses(w, "gpu", procs?.Gpu);
                WriteTopProcesses(w, "vram", procs?.Vram);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            plain = ms.ToArray();
        }
        return new Snapshot
        {
            Ts = ts, Ok = ok, Error = error ?? "", Count = ok ? entries.Count : 0,
            Plain = plain, Game = game ?? "", RtssRunning = rtss != null && rtss.RtssRunning,
        };
    }

    internal static byte[] GzipBytes(byte[] data)
    {
        try
        {
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true))
            {
                gz.Write(data, 0, data.Length);
            }
            return ms.ToArray();
        }
        catch { return null; }
    }

    private static bool KeyMatches(string supplied, string required)
    {
        if (supplied == null) supplied = "";
        byte[] a = Encoding.UTF8.GetBytes(supplied);
        byte[] b = Encoding.UTF8.GetBytes(required ?? "");
        if (a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }

    private static string JsonEscape(string s)
    {
        var sb = new StringBuilder((s ?? "").Length + 8);
        foreach (char c in s ?? "")
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    // ── Layout relay helpers ─────────────────────────────────────────────────

    private static string CanonicalLayout(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string trimmed = text.Trim();
        if (!trimmed.StartsWith("{")) return "";
        try
        {
            LayoutModel m = LayoutModel.FromJsonText(trimmed);
            JsonObject v = m.ToValue();
            v.Remove("_exported");
            return Model.CanonicalJsonString(v);
        }
        catch { return ""; }
    }

    private static bool IsJsonObject(string text)
    {
        string t = (text ?? "").Trim();
        if (!t.StartsWith("{")) return false;
        try { return JsonNode.Parse(t) is JsonObject; } catch { return false; }
    }

    private static bool LayoutEditLocked(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            if (JsonNode.Parse(json) is JsonObject o && o["tabletEditLocked"] is JsonValue v && v.TryGetValue<bool>(out bool b))
                return b;
        }
        catch { }
        return false;
    }

    private static string WithEditLocked(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is JsonObject o)
            {
                o["tabletEditLocked"] = true;
                return o.ToJsonString();
            }
        }
        catch { }
        return json;
    }

    private string PendingLayoutJson()
    {
        lock (_layoutLock)
        {
            if (string.IsNullOrEmpty(_layout.PendingPushJson)) return "";
            try
            {
                if (JsonNode.Parse(_layout.PendingPushJson) is JsonObject o && o["layout"] is JsonObject lo)
                    return lo.ToJsonString();
            }
            catch { }
            return "";
        }
    }

    private void SaveLayoutState(string json)
    {
        try
        {
            Directory.CreateDirectory(_dataDir);
            File.WriteAllText(Path.Combine(_dataDir, "tablet-layout.json"), json);
        }
        catch { }
    }

    private string SnapshotDir() => Path.Combine(_dataDir, "layout-snapshots");

    private static string[] SnapshotFilesLocked(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return Array.Empty<string>();
            string[] files = Directory.GetFiles(dir, "snap-*.json");
            Array.Sort(files, (a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));
            return files;
        }
        catch { return Array.Empty<string>(); }
    }

    private static string SnapshotSource(string raw)
    {
        switch ((raw ?? "").Trim().ToLowerInvariant())
        {
            case "tablet": return "tablet";
            case "restore": return "restore";
            case "import": return "import";
            case "editor": return "editor";
            default: return "sync";
        }
    }

    private static LayoutSnapshotInfo ParseSnapshotInfo(string path)
    {
        try
        {
            string id = Path.GetFileName(path);
            if (id.Length <= 10 || !id.StartsWith("snap-", StringComparison.Ordinal) || !id.EndsWith(".json", StringComparison.Ordinal)) return null;
            string stem = id.Substring(5, id.Length - 10);
            int dash = stem.IndexOf('-');
            string timePart = dash >= 0 ? stem.Substring(0, dash) : stem;
            long.TryParse(timePart, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long ms);
            string source = dash >= 0 ? stem.Substring(dash + 1) : "sync";
            return new LayoutSnapshotInfo { Id = id, Time = ms, Source = SnapshotSource(source) };
        }
        catch { return null; }
    }

    // Caller holds _layoutLock. Writes the layout that is about to be replaced and trims to the newest snapshots.
    private void SaveLayoutSnapshotLocked(string layoutJson, string source)
    {
        if (!IsJsonObject(layoutJson)) return;
        string canon = CanonicalLayout(layoutJson);
        if (string.IsNullOrEmpty(canon)) return;
        string src = SnapshotSource(source);
        string dir = SnapshotDir();
        lock (_snapshotLock)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string[] files = SnapshotFilesLocked(dir);
                if (files.Length > 0)
                {
                    try
                    {
                        if (CanonicalLayout(File.ReadAllText(files[0])) == canon) return;
                    }
                    catch { }
                }
                long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string path;
                do
                {
                    path = Path.Combine(dir, "snap-" + ms.ToString("D13", System.Globalization.CultureInfo.InvariantCulture) + "-" + src + ".json");
                    ms++;
                } while (File.Exists(path));
                File.WriteAllText(path, layoutJson);
                files = SnapshotFilesLocked(dir);
                for (int i = MaxLayoutSnapshots; i < files.Length; i++)
                {
                    try { File.Delete(files[i]); } catch { }
                }
            }
            catch { }
        }
    }

    /// <summary>Lists saved layout snapshots, newest first. Called by the Windows settings view.</summary>
    public List<LayoutSnapshotInfo> ListLayoutSnapshots()
    {
        var list = new List<LayoutSnapshotInfo>();
        lock (_snapshotLock)
        {
            foreach (string file in SnapshotFilesLocked(SnapshotDir()))
            {
                LayoutSnapshotInfo info = ParseSnapshotInfo(file);
                if (info != null && !string.IsNullOrEmpty(info.Id)) list.Add(info);
            }
        }
        return list;
    }

    /// <summary>Returns the current bridge layout JSON. Used by the Windows editor after a snapshot restore.</summary>
    public string CurrentLayoutJson()
    {
        lock (_layoutLock) return _layout.TabletLayoutJson ?? "";
    }

    /// <summary>Restores a saved layout snapshot. Saves the current layout first so the restore can be undone.</summary>
    public bool RestoreLayoutSnapshot(string id, out string error)
    {
        error = "";
        id = (id ?? "").Trim();
        if (id.Length == 0 || Path.GetFileName(id) != id || !id.StartsWith("snap-", StringComparison.Ordinal) || !id.EndsWith(".json", StringComparison.Ordinal))
        {
            error = "Snapshot not found";
            return false;
        }
        string restored = "";
        lock (_snapshotLock)
        {
            try
            {
                string path = Path.Combine(SnapshotDir(), id);
                if (!File.Exists(path)) { error = "Snapshot not found"; return false; }
                restored = File.ReadAllText(path);
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
        if (!IsJsonObject(restored) || string.IsNullOrEmpty(CanonicalLayout(restored)))
        {
            error = "Snapshot is not a valid layout";
            return false;
        }
        lock (_layoutLock)
        {
            if (CanonicalLayout(_layout.TabletLayoutJson) == CanonicalLayout(restored)) return true;
            SaveLayoutSnapshotLocked(_layout.TabletLayoutJson, "restore");
            _layout.TabletLayoutJson = restored.Trim();
            _layout.Rev++;
            _layout.PendingPushJson = "";
            _layout.PendingPushId = "";
            SaveLayoutState(_layout.TabletLayoutJson);
        }
        return true;
    }

    private (bool ok, string id, string error) SaveLayoutPush(string bodyText)
    {
        if (!IsJsonObject(bodyText)) return (false, "", "Layout data is not a JSON object");
        JsonNode parsed;
        try { parsed = JsonNode.Parse(bodyText.Trim()); } catch { return (false, "", "Layout data is not valid JSON"); }
        if (parsed is not JsonObject po) return (false, "", "Layout data is not a JSON object");
        bool full = po["layout"] is JsonObject;
        bool oldDash = po["dashboard"] is JsonObject;
        if (!full && !oldDash) return (false, "", "Layout data has no layout");
        string id = "push_" + Model.UnixMs();
        string trimmed = bodyText.TrimStart();
        string pending = "{\"id\":\"" + id + "\"," + trimmed.Substring(1);
        lock (_layoutLock)
        {
            _layout.PendingPushId = id;
            _layout.PendingPushJson = pending;
        }
        return (true, id, "");
    }

    private void ApplyPushToState(string pendingJson)
    {
        if (string.IsNullOrEmpty(pendingJson)) return;
        try
        {
            if (JsonNode.Parse(pendingJson) is JsonObject v && v["layout"] is JsonObject lo)
            {
                string text;
                lock (_layoutLock)
                {
                    string incoming = lo.ToJsonString();
                    if (CanonicalLayout(_layout.TabletLayoutJson) != CanonicalLayout(incoming))
                        SaveLayoutSnapshotLocked(_layout.TabletLayoutJson, "editor");
                    _layout.TabletLayoutJson = incoming;
                    _layout.Rev++;
                    text = _layout.TabletLayoutJson;
                }
                SaveLayoutState(text);
            }
        }
        catch { }
    }

    private void HandleAck(string bodyText)
    {
        string id = "";
        try
        {
            if (JsonNode.Parse(bodyText) is JsonObject o && o["id"] is JsonValue jv) id = jv.ToString();
        }
        catch { }
        string pending = "";
        bool apply = false;
        lock (_layoutLock)
        {
            if (!string.IsNullOrEmpty(id) && id == _layout.PendingPushId)
            {
                pending = _layout.PendingPushJson;
                apply = true;
            }
        }
        if (apply)
        {
            ApplyPushToState(pending);
            lock (_layoutLock)
            {
                _layout.PendingPushId = "";
                _layout.PendingPushJson = "";
            }
        }
    }

    private (bool ok, string error) HandleStateUpload(string bodyText, bool allowLockChange = false, string source = "editor")
    {
        if (!IsJsonObject(bodyText)) return (false, "Invalid JSON");
        string pendingLayout = PendingLayoutJson();
        bool save = false;
        string text = "";
        lock (_layoutLock)
        {
            // The PC owns the tablet edit lock. A state upload can change the layout, but it cannot unlock the tablet.
            string body = bodyText;
            if (!allowLockChange && !LayoutEditLocked(body) &&
                (LayoutEditLocked(_layout.TabletLayoutJson) || LayoutEditLocked(pendingLayout)))
                body = WithEditLocked(body);
            string incoming = CanonicalLayout(body);
            if (string.IsNullOrEmpty(incoming)) return (false, "Invalid layout");
            bool sameTablet = incoming == CanonicalLayout(_layout.TabletLayoutJson);
            bool samePending = !string.IsNullOrEmpty(pendingLayout) && incoming == CanonicalLayout(pendingLayout);
            if (!sameTablet && !samePending)
            {
                SaveLayoutSnapshotLocked(_layout.TabletLayoutJson, source);
                _layout.TabletLayoutJson = body;
                _layout.Rev++;
                text = _layout.TabletLayoutJson;
                save = true;
            }
        }
        if (save) SaveLayoutState(text);
        return (true, "");
    }

    private string EditorStateJson(string query)
    {
        long wantRev = -1;
        int p = query.IndexOf("rev=", StringComparison.Ordinal);
        if (p >= 0)
        {
            string rest = query.Substring(p + 4);
            int amp = rest.IndexOf('&');
            if (amp >= 0) rest = rest.Substring(0, amp);
            if (long.TryParse(rest.Trim(), out long v)) wantRev = v;
        }
        string layoutText, pendingJson, deviceJson;
        long rev;
        lock (_layoutLock)
        {
            rev = _layout.Rev;
            layoutText = _layout.TabletLayoutJson;
            pendingJson = _layout.PendingPushJson;
            bool include = wantRev != rev && !string.IsNullOrEmpty(layoutText) && IsJsonObject(layoutText);
            string layoutOut = include ? layoutText : "null";
            string pendingOut = string.IsNullOrEmpty(pendingJson) ? "null" : pendingJson;
            lock (_deviceLock) deviceJson = string.IsNullOrEmpty(_deviceJson) ? "null" : _deviceJson;
            string wp = WallpaperVersion();
            return "{\"ok\":true,\"rev\":" + rev + ",\"layout\":" + layoutOut + ",\"pending\":" + pendingOut + ",\"device\":" + deviceJson + ",\"wallpaper\":\"" + JsonEscape(wp) + "\"}";
        }
    }

    // ── HTTP handling ────────────────────────────────────────────────────────

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (int i = 3; i < len; i++)
        {
            if (buf[i] == (byte)'\n' && buf[i - 1] == (byte)'\r' && buf[i - 2] == (byte)'\n' && buf[i - 3] == (byte)'\r')
                return i + 1;
        }
        return -1;
    }

    // Starts a stream client on its own background thread so a long-lived stream never takes a thread-pool thread.
    // Returns true when the stream thread owns the client; false lets the request worker close it.
    private const int DefaultStreamIntervalMs = 250;
    private const int MinStreamIntervalMs = 250;
    private const int MaxStreamIntervalMs = 60000;

    // Reads ?interval=MS from the stream query. Values outside 250-60000 ms are clamped;
    // a missing or invalid value gives 250 ms.
    private static string QueryParam(string query, string key)
    {
        if (string.IsNullOrEmpty(query)) return "";
        foreach (string part in query.Split('&'))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) continue;
            if (!string.Equals(part.Substring(0, eq), key, StringComparison.Ordinal)) continue;
            string raw = part.Substring(eq + 1);
            try { return Uri.UnescapeDataString(raw.Replace("+", " ")); } catch { return raw; }
        }
        return "";
    }

    private static int StreamIntervalFromQuery(string query)
    {
        if (!string.IsNullOrEmpty(query))
        {
            foreach (string part in query.Split('&'))
            {
                if (!part.StartsWith("interval=", StringComparison.Ordinal)) continue;
                if (int.TryParse(part.Substring(9), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v))
                    return Math.Clamp(v, MinStreamIntervalMs, MaxStreamIntervalMs);
                break;
            }
        }
        return DefaultStreamIntervalMs;
    }

    private bool StartSensorsStream(TcpClient client, NetworkStream stream, int intervalMs)
    {
        bool accepted;
        lock (_streamLock)
        {
            accepted = _streamClients < MaxStreamClients;
            if (accepted) _streamClients++;
        }
        if (!accepted)
        {
            Send(stream, 503, "Service Unavailable", "application/json; charset=utf-8",
                Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"too many stream clients\"}"), false);
            return false;
        }
        var thread = new Thread(() =>
        {
            try { ServeSensorsStream(stream, intervalMs); }
            catch { }
            finally
            {
                lock (_streamLock) _streamClients--;
                try { stream.Dispose(); } catch { }
                try { client.Close(); } catch { }
            }
        })
        { IsBackground = true, Name = "hwm-sse" };
        try
        {
            thread.Start();
        }
        catch
        {
            lock (_streamLock) _streamClients--;
            return false;
        }
        return true;
    }

    // Server-Sent Events stream: sends the current snapshot, then the newest snapshot at the
    // client's interval (intervalMs). Runs on a dedicated background thread.
    private void ServeSensorsStream(NetworkStream stream, int intervalMs)
    {
        stream.WriteTimeout = 10000;
        byte[] head = Encoding.UTF8.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            "Content-Type: text/event-stream; charset=utf-8\r\n" +
            "Cache-Control: no-cache\r\n" +
            "Connection: close\r\n" +
            "X-Accel-Buffering: no\r\n\r\n" +
            "retry: 1000\n\n");
        stream.Write(head, 0, head.Length);
        stream.Flush();
        long lastTs = -1;
        long lastWrite = Environment.TickCount64;
        long nextSend = 0;
        while (_running)
        {
            Snapshot next = null;
            lock (_snapLock)
            {
                while (_running)
                {
                    long now = Environment.TickCount64;
                    long wait = nextSend - now;
                    if (_snap.Ts != lastTs)
                    {
                        if (wait <= 0) { next = Current(); break; }
                        Monitor.Wait(_snapLock, (int)Math.Min(wait, 1000));
                    }
                    else
                    {
                        if (wait <= 0) wait = 1000;
                        Monitor.Wait(_snapLock, (int)Math.Min(wait, 1000));
                    }
                }
            }
            if (!_running) break;
            long nowMs = Environment.TickCount64;
            if (next != null)
            {
                byte[] prefix = Encoding.UTF8.GetBytes("id: " + next.Ts.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\ndata: ");
                stream.Write(prefix, 0, prefix.Length);
                stream.Write(next.Plain, 0, next.Plain.Length);
                stream.WriteByte((byte)'\n');
                stream.WriteByte((byte)'\n');
                stream.Flush();
                lastTs = next.Ts;
                lastWrite = nowMs;
                nextSend = nowMs + intervalMs;
            }
            else if (nowMs - lastWrite >= 10000)
            {
                byte[] ping = Encoding.UTF8.GetBytes(": ping\n\n");
                stream.Write(ping, 0, ping.Length);
                stream.Flush();
                lastWrite = nowMs;
            }
        }
    }

    // Returns true when a stream thread owns the client and the caller must not close it.
    private bool HandleClient(TcpClient client)
    {
        NetworkStream stream = client.GetStream();
        stream.ReadTimeout = 4000;
        stream.WriteTimeout = 4000;
        byte[] buf = new byte[8192];
        int len = 0;
        int headerEnd = -1;
        try
        {
            while (len < buf.Length)
            {
                int n = stream.Read(buf, len, buf.Length - len);
                if (n <= 0) break;
                len += n;
                int h = FindHeaderEnd(buf, len);
                if (h >= 0) { headerEnd = h; break; }
            }
        }
        catch { }
        if (len == 0) return false;
        int headEnd = headerEnd >= 0 ? headerEnd : len;
        string head = Encoding.UTF8.GetString(buf, 0, Math.Min(headEnd, len));
        string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
        string first = lines.Length > 0 ? lines[0] : "";
        string[] req = first.Split(' ');
        string method = req.Length > 0 ? req[0].ToUpperInvariant() : "";
        string rawPath = req.Length > 1 ? req[1] : "";
        if (rawPath.Length == 0) return false;
        string path = rawPath, query = "";
        int q = rawPath.IndexOf('?');
        if (q >= 0) { path = rawPath.Substring(0, q); query = rawPath.Substring(q + 1); }
        bool gzipOk = false;
        int contentLength = 0;
        string headerKey = "";
        for (int i = 1; i < lines.Length; i++)
        {
            string lower = lines[i].ToLowerInvariant();
            if (lower.StartsWith("accept-encoding:") && lower.Contains("gzip")) gzipOk = true;
            else if (lower.StartsWith("content-length:"))
                int.TryParse(lines[i].Substring("content-length:".Length).Trim(), out contentLength);
            else if (lower.StartsWith("x-api-key:"))
                headerKey = lines[i].Substring("x-api-key:".Length).Trim();
        }
        bool loopbackClient = false;
        try
        {
            if (client.Client.RemoteEndPoint is IPEndPoint ep) loopbackClient = IPAddress.IsLoopback(ep.Address);
        }
        catch { }
        string requiredKey = AccessKey;
        if (!loopbackClient && requiredKey.Length > 0)
        {
            string suppliedKey = headerKey;
            if (suppliedKey.Length == 0 && query.Length > 0)
            {
                foreach (string part in query.Split('&'))
                {
                    if (!part.StartsWith("key=", StringComparison.Ordinal)) continue;
                    string raw = part.Substring(4);
                    try { suppliedKey = Uri.UnescapeDataString(raw); } catch { suppliedKey = raw; }
                    break;
                }
            }
            if (!KeyMatches(suppliedKey, requiredKey))
            {
                Send(stream, 401, "Unauthorized", "application/json; charset=utf-8",
                    Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"access key required\"}"), false);
                return false;
            }
        }
        byte[] body = Array.Empty<byte>();
        try
        {
            const int MAX_BODY = 2 * 1024 * 1024;
            if (contentLength > 0)
            {
                if (contentLength > MAX_BODY)
                {
                    Send(stream, 413, "Payload Too Large", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"too large\"}"), false);
                    return false;
                }
                var ms = new MemoryStream(Math.Min(contentLength, 65536));
                if (headerEnd >= 0 && len > headerEnd)
                {
                    int take = Math.Min(len - headerEnd, contentLength);
                    ms.Write(buf, headerEnd, take);
                }
                while (ms.Length < contentLength)
                {
                    int want = (int)Math.Min(contentLength - ms.Length, buf.Length);
                    int n = stream.Read(buf, 0, want);
                    if (n <= 0) break;
                    ms.Write(buf, 0, n);
                }
                body = ms.ToArray();
            }
        }
        catch { }
        string bodyText = Encoding.UTF8.GetString(body);
        Snapshot s = Current();

        switch (method + " " + path)
        {
            case "GET /api/v1/sensors/stream":
            case "GET /sensors/stream":
                return StartSensorsStream(client, stream, StreamIntervalFromQuery(query));
            case "GET /api/v1/sensors":
            case "GET /sensors":
                if (gzipOk)
                {
                    byte[] gz = s.GzipBody();
                    if (gz != null && gz.Length > 0)
                    {
                        Send(stream, 200, "OK", "application/json; charset=utf-8", gz, true);
                        return false;
                    }
                }
                Send(stream, 200, "OK", "application/json; charset=utf-8", s.Plain, false);
                return false;
            case "GET /status":
                Send(stream, 200, "OK", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(StatusTextOf(s)), false);
                return false;
            case "GET /api/v1/games":
                RtssSample rtss;
                string game;
                lock (_statusLock) { rtss = _status.Rtss.Clone(); game = _status.Game; }
                List<string> list = null;
                ISensorProvider activeProvider = _provider;
                if (activeProvider != null)
                {
                    try { list = activeProvider.RunningApps(); } catch { list = null; }
                }
                if (list == null) list = new List<string>();
                var gsb = new StringBuilder();
                gsb.Append("{\"rtss\":").Append(rtss.RtssRunning ? "true" : "false");
                gsb.Append(",\"running\":\"").Append(JsonEscape(game)).Append("\",\"games\":[");
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) gsb.Append(',');
                    gsb.Append('"').Append(JsonEscape(list[i])).Append('"');
                }
                gsb.Append("]}");
                Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(gsb.ToString()), false);
                return false;
            case "GET /api/v1/layout":
                {
                    string pending;
                    lock (_layoutLock) pending = _layout.PendingPushJson;
                    string bodyOut = string.IsNullOrEmpty(pending) ? "{\"ok\":true,\"push\":null}" : "{\"ok\":true,\"push\":" + pending + "}";
                    Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(bodyOut), false);
                    return false;
                }
            case "POST /api/v1/layout":
                {
                    var r = SaveLayoutPush(bodyText);
                    if (r.ok)
                    {
                        string bodyOut = "{\"ok\":true,\"id\":\"" + JsonEscape(r.id) + "\"}";
                        Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(bodyOut), false);
                    }
                    else
                    {
                        string bodyOut = "{\"ok\":false,\"error\":\"" + JsonEscape(r.error) + "\"}";
                        Send(stream, 400, "Bad Request", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(bodyOut), false);
                    }
                    return false;
                }
            case "GET /api/v1/device":
                {
                    string dev;
                    lock (_deviceLock) dev = _deviceJson;
                    string bodyOut = string.IsNullOrEmpty(dev) ? "{\"ok\":true,\"device\":null}" : "{\"ok\":true,\"device\":" + dev + "}";
                    Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(bodyOut), false);
                    return false;
                }
            case "POST /api/v1/device":
                {
                    JsonObject parsed = null;
                    try { parsed = JsonNode.Parse(bodyText.Trim()) as JsonObject; } catch { }
                    bool valid = false;
                    if (parsed != null)
                    {
                        long w = JsonInt64(parsed["width"]);
                        long h = JsonInt64(parsed["height"]);
                        valid = w > 0 && h > 0;
                    }
                    if (valid)
                    {
                        string canonical = parsed.ToJsonString();
                        lock (_deviceLock) _deviceJson = canonical;
                        try
                        {
                            Directory.CreateDirectory(_dataDir);
                            File.WriteAllText(Path.Combine(_dataDir, "device.json"), canonical);
                        }
                        catch { }
                        Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), false);
                    }
                    else
                    {
                        Send(stream, 400, "Bad Request", "application/json; charset=utf-8",
                            Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"invalid device report\"}"), false);
                    }
                    return false;
                }
            case "POST /api/v1/layout/ack":
                HandleAck(bodyText);
                Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), false);
                return false;
            case "POST /api/v1/layout/state":
                {
                    var r = HandleStateUpload(bodyText, false, QueryParam(query, "source"));
                    if (r.ok) Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), false);
                    else
                    {
                        string bodyOut = "{\"ok\":false,\"error\":\"" + JsonEscape(r.error) + "\"}";
                        Send(stream, 400, "Bad Request", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(bodyOut), false);
                    }
                    return false;
                }
            case "GET /api/v1/layout/snapshots":
                {
                    List<LayoutSnapshotInfo> snaps = ListLayoutSnapshots();
                    var sb = new StringBuilder();
                    sb.Append("{\"ok\":true,\"snapshots\":[");
                    for (int i = 0; i < snaps.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append("{\"id\":\"").Append(JsonEscape(snaps[i].Id))
                          .Append("\",\"time\":").Append(snaps[i].Time.ToString(System.Globalization.CultureInfo.InvariantCulture))
                          .Append(",\"source\":\"").Append(JsonEscape(snaps[i].Source)).Append("\"}");
                    }
                    sb.Append("]}");
                    Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(sb.ToString()), false);
                    return false;
                }
            case "POST /api/v1/layout/snapshots/restore":
                {
                    string id = "";
                    try
                    {
                        if (JsonNode.Parse(bodyText.Trim()) is JsonObject o && o["id"] is JsonValue jv && jv.TryGetValue<string>(out string sid))
                            id = sid ?? "";
                    }
                    catch { }
                    if (RestoreLayoutSnapshot(id, out string err))
                    {
                        Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), false);
                    }
                    else
                    {
                        string bodyOut = "{\"ok\":false,\"error\":\"" + JsonEscape(err ?? "Restore failed") + "\"}";
                        Send(stream, 400, "Bad Request", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(bodyOut), false);
                    }
                    return false;
                }
            case "GET /api/v1/editor/state":
                Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(EditorStateJson(query)), false);
                return false;
            case "GET /api/v1/wallpaper":
                {
                    string wp = _wallpaperPath;
                    byte[] img = null;
                    if (!string.IsNullOrEmpty(wp))
                    {
                        try { if (File.Exists(wp)) img = File.ReadAllBytes(wp); } catch { img = null; }
                    }
                    if (img != null && img.Length > 0)
                    {
                        Send(stream, 200, "OK", "image/jpeg", img, false, "X-Wallpaper-Version: " + WallpaperVersion() + "\r\n");
                    }
                    else
                    {
                        Send(stream, 404, "Not Found", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"no wallpaper\"}"), false);
                    }
                    return false;
                }
            case "GET /":
                if (!string.IsNullOrEmpty(WebUiHtml))
                {
                    Send(stream, 200, "OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(WebUiHtml), false);
                    return false;
                }
                Send(stream, 200, "OK", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(RootTextOf(s)), false);
                return false;
            default:
                Send(stream, 404, "Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("not found"), false);
                return false;
        }
    }

    private static long JsonInt64(JsonNode n)
    {
        if (n is not JsonValue v) return 0;
        try
        {
            if (v.TryGetValue<long>(out long l)) return l;
            if (v.TryGetValue<int>(out int i)) return i;
            if (v.TryGetValue<double>(out double d)) return (long)d;
            if (v.TryGetValue<string>(out string s) && long.TryParse(s, out long p)) return p;
        }
        catch { }
        return 0;
    }

    private static void Send(NetworkStream stream, int code, string reason, string ctype, byte[] body, bool gzip, string extraHeaders = null)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
            sb.Append("Content-Type: ").Append(ctype).Append("\r\n");
            sb.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            if (gzip) sb.Append("Content-Encoding: gzip\r\n");
            if (!string.IsNullOrEmpty(extraHeaders)) sb.Append(extraHeaders);
            sb.Append("Cache-Control: no-store\r\nConnection: close\r\n\r\n");
            byte[] head = Encoding.UTF8.GetBytes(sb.ToString());
            stream.Write(head, 0, head.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
            // Let the client close first: closing right after the body can cut the last bytes
            // on some links (for example the Android emulator user-mode network).
            stream.ReadTimeout = 1200;
            byte[] sink = new byte[64];
            while (true)
            {
                int n = stream.Read(sink, 0, sink.Length);
                if (n <= 0) break;
            }
        }
        catch { }
    }
}
