// Editor network worker: sensor polling, editor state polling, layout push, discovery and tests (port of net.rs).

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using HardwareMonitor.Bridge;

namespace HardwareMonitor;

public sealed class StateEvt
{
    public bool Ok;
    public string Error = "";
    public long Rev = -1;
    public JsonNode Layout;
    public bool HasPending;
    public string PendingId = "";
    public JsonNode Device;
}

public sealed class GameList
{
    public bool Ok;
    public string Error = "";
    public bool Rtss;
    public string Running = "";
    public List<string> Games = new();
}

public enum NetEventKind { Sensors, PushDone, State, Games, Discovered, TestDone, HostChanged }

public sealed class NetEvent
{
    public NetEventKind Kind;
    public DashSnapshot Snapshot;
    public bool Ok;
    public string Id = "";
    public string Error = "";
    public long Gen;
    public StateEvt State;
    public GameList GameList;
    public string Host = "";
    public uint Req;
    public int LatencyMs;
    public int Count;
}

public sealed class NetWorker
{
    private enum CmdKind { SetHost, SetRefreshMs, Push, FetchGames, RefreshSensors, Discover, Test, SetPaused }

    private sealed class Cmd
    {
        public CmdKind Kind;
        public string Host = "";
        public bool AllowDiscover;
        public long Gen;
        public uint Req;
        public long TimeoutMs;
        public string Envelope = "";
        public bool Paused;
        public int RefreshMs;
    }

    private static readonly HttpClient Http = CreateHttp();

    public readonly ConcurrentQueue<NetEvent> Events = new();

    private readonly object _cmdLock = new();
    private readonly Queue<Cmd> _cmds = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread _thread;
    private volatile bool _stop;

    // SSE sensor stream (dedicated thread, falls back to polling when the stream is not available).
    private static readonly HttpClient StreamHttp = CreateStreamHttp();
    private readonly object _streamLock = new();
    private Thread _streamThread;
    private CancellationTokenSource _streamCts;
    private string _streamHostWanted = "";
    private bool _streamPaused;
    private int _streamIntervalWanted = 250;
    private volatile bool _streamStop;
    private volatile bool _streamActive;
    private long _streamLastMs;
    private long _streamQueuedTs;
    private bool _streamAnnounced;
    private readonly ConcurrentQueue<(long ts, string json)> _streamQueue = new();

    private string _host = "";
    private bool _allowDiscover;
    private int _refreshMs = 250;
    private bool _paused;
    private long _knownRev = -1;
    private long _nextSensors, _nextState, _nextDiscover;
    private int _discovering; // 0/1
    private long _lastSensorsOk; // 0 = never
    private bool _connectedPrev;
    private string _lastError = "";
    private List<SensorEntry> _lastCatalog = new();
    private string _lastGame = "", _lastLang = "";
    private WeatherData _lastWeather = new();
    private bool _stateOkPrev = true;

    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(900),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(4500) };
    }

    private static HttpClient CreateStreamHttp()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(900),
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Start(string host, bool allowDiscover, int refreshMs)
    {
        _host = host ?? "";
        _allowDiscover = allowDiscover;
        _refreshMs = Math.Clamp(refreshMs, 250, 60000);
        _nextSensors = _nextState = _nextDiscover = Environment.TickCount64;
        _stop = false;
        lock (_streamLock) { _streamHostWanted = _host; _streamPaused = false; _streamIntervalWanted = _refreshMs; }
        _streamStop = false;
        _thread = new Thread(Loop) { IsBackground = true, Name = "hwmon-net" };
        _thread.Start();
        _streamThread = new Thread(StreamLoop) { IsBackground = true, Name = "hwmon-sse" };
        _streamThread.Start();
    }

    public void Stop()
    {
        _stop = true;
        StopStreamThread();
        lock (_cmdLock) _cmds.Enqueue(new Cmd { Kind = CmdKind.SetPaused, Paused = true });
        _wake.Set();
        try { _thread?.Join(1500); } catch { }
    }

    private void CancelStream()
    {
        lock (_streamLock)
        {
            try { _streamCts?.Cancel(); } catch { }
        }
    }

    private void StopStreamThread()
    {
        _streamStop = true;
        lock (_streamLock) { _streamPaused = true; }
        CancelStream();
        try { _streamThread?.Join(600); } catch { }
    }

    public void SetHost(string host, bool allowDiscover) { Enqueue(new Cmd { Kind = CmdKind.SetHost, Host = host ?? "", AllowDiscover = allowDiscover }); }
    public void SetRefreshMs(int ms) { Enqueue(new Cmd { Kind = CmdKind.SetRefreshMs, RefreshMs = ms }); }
    public void Push(string envelope, long gen) { Enqueue(new Cmd { Kind = CmdKind.Push, Envelope = envelope, Gen = gen }); }
    public void FetchGames() { Enqueue(new Cmd { Kind = CmdKind.FetchGames }); }
    public void RefreshSensors() { Enqueue(new Cmd { Kind = CmdKind.RefreshSensors }); }
    public void Discover(long timeoutMs, uint req) { Enqueue(new Cmd { Kind = CmdKind.Discover, TimeoutMs = timeoutMs, Req = req }); }
    public void Test(string host, uint req) { Enqueue(new Cmd { Kind = CmdKind.Test, Host = host, Req = req }); }
    public void SetPaused(bool paused) { Enqueue(new Cmd { Kind = CmdKind.SetPaused, Paused = paused }); }

    private void Enqueue(Cmd c)
    {
        lock (_cmdLock) _cmds.Enqueue(c);
        _wake.Set();
    }

    private static string ShortErr(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return "error";
        string m = msg.Split('\n')[0].Trim();
        return m.Length > 140 ? m.Substring(0, 140) + "..." : m;
    }

    private static string HttpGet(string url)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            using HttpResponseMessage resp = Http.Send(req);
            string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode)
                return throwHttp((int)resp.StatusCode, body);
            return body;
        }
        catch (HttpRequestException e) { throw new NetException(ShortErr(e.Message)); }
        catch (TaskCanceledException) { throw new NetException(Loc.T("timed out")); }
        catch (NetException) { throw; }
        catch (Exception e) { throw new NetException(ShortErr(e.Message)); }
    }

    private static string throwHttp(int code, string body)
    {
        body = (body ?? "").Trim();
        if (body.Length > 160) body = body.Substring(0, 160);
        throw new NetException("HTTP " + code + (body.Length > 0 ? ": " + body : ""));
    }

    private static string HttpPostJson(string url, string body)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using HttpResponseMessage resp = Http.Send(req);
            string text = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) return throwHttp((int)resp.StatusCode, text);
            return text;
        }
        catch (HttpRequestException e) { throw new NetException(ShortErr(e.Message)); }
        catch (TaskCanceledException) { throw new NetException(Loc.T("timed out")); }
        catch (NetException) { throw; }
        catch (Exception e) { throw new NetException(ShortErr(e.Message)); }
    }

    private sealed class NetException : Exception
    {
        public NetException(string m) : base(m) { }
    }

    private void Loop()
    {
        Emit(new NetEvent { Kind = NetEventKind.HostChanged, Host = _host });
        while (!_stop)
        {
            while (true)
            {
                Cmd c = null;
                lock (_cmdLock)
                {
                    if (_cmds.Count > 0) c = _cmds.Dequeue();
                }
                if (c == null) break;
                try { HandleCmd(c); } catch { }
            }
            if (_paused)
            {
                _wake.WaitOne(500);
                continue;
            }
            try { Step(); } catch { }
            int wait = NextWaitMs();
            _wake.WaitOne(wait);
        }
    }

    private void Emit(NetEvent e) => Events.Enqueue(e);

    private void HandleCmd(Cmd c)
    {
        long now = Environment.TickCount64;
        switch (c.Kind)
        {
            case CmdKind.SetHost:
                _host = Model.NormalizeAddress(c.Host);
                _allowDiscover = c.AllowDiscover;
                lock (_streamLock) { _streamHostWanted = _host; }
                CancelStream();
                Interlocked.Exchange(ref _streamQueuedTs, 0);
                while (_streamQueue.TryDequeue(out _)) { }
                _streamAnnounced = false;
                _knownRev = -1;
                _lastSensorsOk = 0;
                _connectedPrev = false;
                _lastError = "";
                _nextSensors = now;
                _nextState = now;
                Emit(new NetEvent { Kind = NetEventKind.HostChanged, Host = _host });
                break;
            case CmdKind.SetRefreshMs:
                {
                    int ms = Math.Clamp(c.RefreshMs, 250, 60000);
                    bool intervalChanged;
                    lock (_streamLock)
                    {
                        intervalChanged = _streamIntervalWanted != ms;
                        _streamIntervalWanted = ms;
                    }
                    _refreshMs = ms;
                    // Reopen the live stream so the new interval starts at once.
                    if (intervalChanged) CancelStream();
                }
                break;
            case CmdKind.Push:
                {
                    bool ok = false; string id = ""; string err = "";
                    try
                    {
                        if (string.IsNullOrEmpty(_host)) err = Loc.T("No bridge address");
                        else
                        {
                            string text = HttpPostJson("http://" + _host + "/api/v1/layout", c.Envelope);
                            JsonNode root = JsonNode.Parse(text);
                            ok = root is JsonObject o && JsonBool(o["ok"]);
                            id = root?["id"]?.ToString() ?? "";
                            if (!ok) err = root?["error"]?.ToString() ?? "Bridge refused the layout";
                        }
                    }
                    catch (Exception e) { err = (e is NetException ? e.Message : ShortErr(e.Message)); }
                    Emit(new NetEvent { Kind = NetEventKind.PushDone, Ok = ok, Id = id, Error = err, Gen = c.Gen });
                }
                break;
            case CmdKind.FetchGames:
                Emit(new NetEvent { Kind = NetEventKind.Games, GameList = FetchGamesNow() });
                break;
            case CmdKind.RefreshSensors:
                _nextSensors = now;
                break;
            case CmdKind.Discover:
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string h = DiscoverUdp(c.TimeoutMs);
                    Emit(new NetEvent { Kind = NetEventKind.Discovered, Host = h ?? "", Req = c.Req });
                });
                break;
            case CmdKind.Test:
                {
                    var sw = Stopwatch.StartNew();
                    bool ok = false; string err = ""; int count = 0;
                    try
                    {
                        if (string.IsNullOrEmpty(c.Host)) err = Loc.T("No bridge address");
                        else
                        {
                            string text = HttpGet("http://" + c.Host + "/api/v1/sensors");
                            DashSnapshot snap = DashSnapshot.Parse(text, c.Host, 0);
                            if (!snap.Connected) err = string.IsNullOrEmpty(snap.Error) ? Loc.T("Bridge error") : snap.Error;
                            else { ok = true; count = snap.Catalog.Count; }
                        }
                    }
                    catch (Exception e) { err = e is NetException ? e.Message : ShortErr(e.Message); }
                    Emit(new NetEvent { Kind = NetEventKind.TestDone, Ok = ok, Host = c.Host, LatencyMs = (int)Math.Min(sw.ElapsedMilliseconds, int.MaxValue), Count = count, Error = err, Req = c.Req });
                }
                break;
            case CmdKind.SetPaused:
                _paused = c.Paused;
                lock (_streamLock) { _streamPaused = c.Paused; }
                if (c.Paused) CancelStream();
                else { _nextSensors = now; _nextState = now; }
                break;
        }
    }

    private void Step()
    {
        long now = Environment.TickCount64;
        bool hostEmpty = string.IsNullOrEmpty(_host);
        bool streamGot = DrainStream(now);
        bool streamLive = streamGot || (_streamActive && !hostEmpty && now - Interlocked.Read(ref _streamLastMs) < 5000);
        if (now >= _nextSensors)
        {
            if (hostEmpty)
            {
                if (_allowDiscover && Interlocked.CompareExchange(ref _discovering, 1, 0) == 0 && now >= _nextDiscover)
                {
                    _nextDiscover = now + 3000;
                    SpawnDiscover(1400, 0);
                }
                _nextSensors = now + 500;
            }
            else if (streamLive)
            {
                // The SSE stream is delivering snapshots; HTTP polling is only the fallback.
                _nextSensors = now + 1000;
            }
            else
            {
                try
                {
                    var swLat = Stopwatch.StartNew();
                    string text = HttpGet("http://" + _host + "/api/v1/sensors");
                    int latency = (int)swLat.ElapsedMilliseconds;
                    DashSnapshot snap = DashSnapshot.Parse(text, _host, latency);
                    Emit(new NetEvent { Kind = NetEventKind.HostChanged, Host = _host });
                    _lastCatalog = snap.Catalog;
                    _lastGame = snap.Game;
                    _lastLang = snap.Lang;
                    _lastWeather = snap.Weather;
                    _lastSensorsOk = now;
                    _connectedPrev = true;
                    _lastError = "";
                    snap.Connected = true;
                    Emit(new NetEvent { Kind = NetEventKind.Sensors, Snapshot = snap });
                    _nextSensors = now + Math.Max(_refreshMs, 250);
                }
                catch (Exception ex)
                {
                    string e = ex is NetException ? ex.Message : ShortErr(ex.Message);
                    bool wasConnected = _connectedPrev;
                    _connectedPrev = false;
                    _lastSensorsOk = 0;
                    if (wasConnected || e != _lastError)
                    {
                        _lastError = e;
                        Emit(new NetEvent
                        {
                            Kind = NetEventKind.Sensors,
                            Snapshot = new DashSnapshot
                            {
                                Connected = false, Error = e, Host = _host,
                                Catalog = new List<SensorEntry>(_lastCatalog),
                                Game = _lastGame, Lang = _lastLang, Weather = _lastWeather.Clone(),
                            },
                        });
                    }
                    if (_allowDiscover && Interlocked.CompareExchange(ref _discovering, 1, 0) == 0 && now >= _nextDiscover)
                    {
                        _nextDiscover = now + 3000;
                        SpawnDiscover(1400, 0);
                    }
                    _nextSensors = now + (wasConnected ? Math.Max(_refreshMs, 250) : 1000);
                }
            }
        }

        bool sensorsRecent = _lastSensorsOk > 0 && now - _lastSensorsOk < 3000;
        if (!_paused && sensorsRecent && !hostEmpty && now >= _nextState)
        {
            _nextState = now + 500;
            try
            {
                StateEvt st = FetchState(_host, _knownRev);
                if (st.Rev >= 0) _knownRev = st.Rev;
                _stateOkPrev = true;
                Emit(new NetEvent { Kind = NetEventKind.State, State = st });
            }
            catch (Exception ex)
            {
                if (_stateOkPrev)
                {
                    _stateOkPrev = false;
                    string e = ex is NetException ? ex.Message : ShortErr(ex.Message);
                    Emit(new NetEvent { Kind = NetEventKind.State, State = new StateEvt { Ok = false, Error = e } });
                }
            }
        }
    }

    private int NextWaitMs()
    {
        long now = Environment.TickCount64;
        long wait = Math.Max(15, _nextSensors - now);
        bool hostEmpty = string.IsNullOrEmpty(_host);
        if (hostEmpty)
        {
            if (_allowDiscover && _discovering == 0) wait = Math.Min(wait, Math.Max(15, _nextDiscover - now));
        }
        else
        {
            bool sensorsRecent = _lastSensorsOk > 0 && now - _lastSensorsOk < 3000;
            if (sensorsRecent) wait = Math.Min(wait, Math.Max(15, _nextState - now));
            else if (_allowDiscover && _discovering == 0) wait = Math.Min(wait, Math.Max(15, _nextDiscover - now));
        }
        return (int)Math.Clamp(wait, 15, 2000);
    }

    // Emits the newest snapshot received from the SSE stream, if any.
    private bool DrainStream(long now)
    {
        bool any = false;
        (long ts, string json) item = default;
        while (_streamQueue.TryDequeue(out (long ts, string json) q))
        {
            item = q;
            any = true;
        }
        if (!any) return false;
        try
        {
            DashSnapshot snap = DashSnapshot.Parse(item.json, _host, 0);
            snap.Connected = true;
            _lastCatalog = snap.Catalog;
            _lastGame = snap.Game;
            _lastLang = snap.Lang;
            _lastWeather = snap.Weather;
            _lastSensorsOk = now;
            _connectedPrev = true;
            _lastError = "";
            if (!_streamAnnounced)
            {
                _streamAnnounced = true;
                Emit(new NetEvent { Kind = NetEventKind.HostChanged, Host = _host });
            }
            Emit(new NetEvent { Kind = NetEventKind.Sensors, Snapshot = snap });
            return true;
        }
        catch { return false; }
    }

    private void StreamLoop()
    {
        while (!_streamStop)
        {
            string host;
            bool paused;
            int interval;
            lock (_streamLock) { host = _streamHostWanted; paused = _streamPaused; interval = _streamIntervalWanted; }
            if (paused || string.IsNullOrEmpty(host))
            {
                _streamActive = false;
                Thread.Sleep(80);
                continue;
            }
            var cts = new CancellationTokenSource();
            lock (_streamLock) _streamCts = cts;
            int result; // 0 = dropped, 1 = bridge refused the stream, 2 = cancelled
            try { result = RunStream(host, interval, cts.Token); }
            catch { result = cts.IsCancellationRequested ? 2 : 0; }
            _streamActive = false;
            _streamAnnounced = false;
            lock (_streamLock) { if (ReferenceEquals(_streamCts, cts)) _streamCts = null; }
            try { cts.Dispose(); } catch { }
            if (_streamStop) break;
            string wanted;
            bool pausedNow;
            lock (_streamLock) { wanted = _streamHostWanted; pausedNow = _streamPaused; }
            if (result == 2 || wanted != host || pausedNow)
            {
                Volatile.Write(ref _nextSensors, Environment.TickCount64);
                _wake.Set();
                Thread.Sleep(50);
                continue;
            }
            // Stream dropped: fall back to HTTP polling at once and retry the stream shortly.
            Volatile.Write(ref _nextSensors, Environment.TickCount64);
            _wake.Set();
            Thread.Sleep(result == 1 ? 30000 : 1000);
        }
    }

    private int RunStream(string host, int intervalMs, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + host + "/api/v1/sensors/stream?interval=" + intervalMs.ToString(CultureInfo.InvariantCulture));
        req.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
        using HttpResponseMessage resp = StreamHttp.Send(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            // Old bridge (404) or too many stream clients (503): keep polling.
            return ct.IsCancellationRequested ? 2 : 1;
        }
        using Stream stream = resp.Content.ReadAsStream(ct);
        byte[] buf = new byte[8192];
        var sb = new StringBuilder();
        long lastIo = Environment.TickCount64;
        while (!ct.IsCancellationRequested)
        {
            int n;
            try { n = stream.ReadAsync(buf, 0, buf.Length, ct).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { return 2; }
            catch { return ct.IsCancellationRequested ? 2 : 0; }
            if (n <= 0) return 2;
            lastIo = Environment.TickCount64;
            Volatile.Write(ref _streamLastMs, lastIo);
            sb.Append(Encoding.UTF8.GetString(buf, 0, n));
            while (true)
            {
                string all = sb.ToString();
                int nl = all.IndexOf('\n');
                if (nl < 0) break;
                string line = all.Substring(0, nl).TrimEnd('\r');
                sb.Remove(0, nl + 1);
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                string json = line.Substring(5).Trim();
                if (json.Length == 0) continue;
                long ts = 0;
                int ti = json.IndexOf("\"ts\":", StringComparison.Ordinal);
                if (ti >= 0)
                {
                    int p = ti + 5, e = p;
                    while (e < json.Length && char.IsAsciiDigit(json[e])) e++;
                    long.TryParse(json.AsSpan(p, e - p), out ts);
                }
                if (ts != 0 && ts == Interlocked.Read(ref _streamQueuedTs)) continue;
                if (ts != 0) Interlocked.Exchange(ref _streamQueuedTs, ts);
                _streamQueue.Enqueue((ts, json));
                _streamActive = true;
                Volatile.Write(ref _streamLastMs, Environment.TickCount64);
                _wake.Set();
            }
            if (Environment.TickCount64 - lastIo > 30000) return 0;
        }
        return 2;
    }

    private void SpawnDiscover(long timeoutMs, uint req)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                string h = DiscoverUdp(timeoutMs);
                Emit(new NetEvent { Kind = NetEventKind.Discovered, Host = h ?? "", Req = req });
            }
            finally { Interlocked.Exchange(ref _discovering, 0); }
        });
    }

    private static StateEvt FetchState(string host, long knownRev)
    {
        string url = "http://" + host + "/api/v1/editor/state" + (knownRev >= 0 ? "?rev=" + knownRev.ToString(CultureInfo.InvariantCulture) : "");
        string text = HttpGet(url);
        JsonNode root;
        try { root = JsonNode.Parse(text); } catch { throw new NetException(Loc.T("Invalid editor state")); }
        if (root is not JsonObject o) throw new NetException(Loc.T("Invalid editor state"));
        var st = new StateEvt { Ok = true };
        try
        {
            if (o["rev"] is JsonValue rv)
            {
                if (rv.TryGetValue<long>(out long r)) st.Rev = r;
                else if (rv.TryGetValue<double>(out double d)) st.Rev = (long)d;
                else if (rv.TryGetValue<int>(out int iv)) st.Rev = iv;
            }
        }
        catch { }
        if (o["pending"] is JsonObject po)
        {
            st.HasPending = true;
            st.PendingId = po["id"]?.ToString() ?? "";
        }
        if (o["layout"] is JsonObject lo) st.Layout = lo.DeepClone();
        if (o["device"] is JsonObject dobj) st.Device = dobj.DeepClone();
        return st;
    }

    private static bool JsonBool(JsonNode n)
    {
        if (n is JsonValue jv)
        {
            if (jv.TryGetValue<bool>(out bool b)) return b;
            if (jv.TryGetValue<string>(out string s)) return s.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private GameList FetchGamesNow()
    {
        var g = new GameList();
        if (string.IsNullOrEmpty(_host)) { g.Error = Loc.T("no address"); return g; }
        try
        {
            string text = HttpGet("http://" + _host + "/api/v1/games");
            JsonNode root = JsonNode.Parse(text);
            if (root is not JsonObject o) { g.Error = Loc.T("invalid response"); return g; }
            g.Rtss = JsonBool(o["rtss"]);
            g.Running = (o["running"]?.ToString() ?? "").Trim();
            if (o["games"] is JsonArray arr)
            {
                foreach (JsonNode n in arr)
                {
                    string s = (n?.ToString() ?? "").Trim();
                    if (s.Length > 0) g.Games.Add(s);
                }
            }
            g.Ok = true;
        }
        catch (Exception e) { g.Error = e is NetException ? e.Message : ShortErr(e.Message); }
        return g;
    }

    /// UDP discovery on port 48765 (same probe as the Android app).
    public static string DiscoverUdp(long timeoutMs)
    {
        try
        {
            using var sock = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
            sock.EnableBroadcast = true;
            sock.Client.ReceiveTimeout = 220;
            byte[] probe = Encoding.ASCII.GetBytes("HWMON_BRIDGE_DISCOVER");
            long start = Environment.TickCount64;
            long end = start + Math.Max(timeoutMs, 600);
            long nextSend = start;
            while (Environment.TickCount64 < end)
            {
                long now = Environment.TickCount64;
                if (now >= nextSend)
                {
                    nextSend = now + 650;
                    try { sock.Send(probe, probe.Length, new IPEndPoint(IPAddress.Broadcast, 48765)); } catch { }
                    try { sock.Send(probe, probe.Length, new IPEndPoint(IPAddress.Loopback, 48765)); } catch { }
                }
                try
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = sock.Receive(ref from);
                    string text = Encoding.UTF8.GetString(data);
                    int pos = text.IndexOf("\"port\"", StringComparison.Ordinal);
                    if (pos >= 0)
                    {
                        string rest = text.Substring(pos + 6);
                        var digits = new StringBuilder();
                        foreach (char c in rest)
                        {
                            if (char.IsAsciiDigit(c)) digits.Append(c);
                            else if (digits.Length > 0) break;
                        }
                        if (int.TryParse(digits.ToString(), out int port) && port > 0)
                        {
                            IPAddress ip = from.Address.IsIPv4MappedToIPv6 ? from.Address.MapToIPv4() : from.Address;
                            string ipStr = IPAddress.IsLoopback(ip) ? "127.0.0.1" : ip.ToString();
                            return ipStr + ":" + port;
                        }
                    }
                }
                catch (SocketException se)
                {
                    if (se.SocketErrorCode != SocketError.TimedOut && se.SocketErrorCode != SocketError.WouldBlock)
                        Thread.Sleep(20);
                }
            }
        }
        catch { }
        return null;
    }
}
