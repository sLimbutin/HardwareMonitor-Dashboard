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

    private string _host = "";
    private bool _allowDiscover;
    private int _refreshMs = 4000;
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

    public void Start(string host, bool allowDiscover, int refreshMs)
    {
        _host = host ?? "";
        _allowDiscover = allowDiscover;
        _refreshMs = Math.Max(refreshMs, 1000);
        _nextSensors = _nextState = _nextDiscover = Environment.TickCount64;
        _stop = false;
        _thread = new Thread(Loop) { IsBackground = true, Name = "hwmon-net" };
        _thread.Start();
    }

    public void Stop()
    {
        _stop = true;
        lock (_cmdLock) _cmds.Enqueue(new Cmd { Kind = CmdKind.SetPaused, Paused = true });
        _wake.Set();
        try { _thread?.Join(1500); } catch { }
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
                _knownRev = -1;
                _lastSensorsOk = 0;
                _connectedPrev = false;
                _lastError = "";
                _nextSensors = now;
                _nextState = now;
                Emit(new NetEvent { Kind = NetEventKind.HostChanged, Host = _host });
                break;
            case CmdKind.SetRefreshMs:
                _refreshMs = Math.Max(c.RefreshMs, 1000);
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
                if (!_paused) { _nextSensors = now; _nextState = now; }
                break;
        }
    }

    private void Step()
    {
        long now = Environment.TickCount64;
        bool hostEmpty = string.IsNullOrEmpty(_host);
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
                    _nextSensors = now + Math.Max(_refreshMs, 1000);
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
                    _nextSensors = now + (wasConnected ? Math.Max(_refreshMs, 1000) : 1000);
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
