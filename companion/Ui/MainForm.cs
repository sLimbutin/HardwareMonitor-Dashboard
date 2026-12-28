// Main companion window: top bar, dashboard/settings/card editor views, sync engine, tray icon.

using System.Drawing.Imaging;
using System.Text;
using System.Text.Json.Nodes;
using HardwareMonitor.Bridge;

namespace HardwareMonitor;

public sealed class DeviceInfo
{
    public string Manufacturer = "", Model = "", Device = "", Android = "";
    public int Sdk, Width, Height, DensityDpi;
    public double Density;
    public bool EditLocked, HasEditLock;

    public string DisplayName()
    {
        string m = Model.Trim();
        string maker = Manufacturer.Trim();
        if (m.Length > 0 && maker.Length > 0 && !maker.Equals("unknown", StringComparison.OrdinalIgnoreCase))
            return maker + " " + m;
        if (m.Length > 0) return m;
        if (Device.Trim().Length > 0) return Device.Trim();
        return "Android tablet";
    }

    public string AndroidText()
    {
        if (!string.IsNullOrEmpty(Android)) return "Android " + Android;
        if (Sdk > 0) return "API " + Sdk;
        return "Android";
    }

    public string Fingerprint() => string.Join("|", Manufacturer, Model, Device, Android, Sdk, Width, Height, DensityDpi, Density.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));

    private static string S(JsonNode o, string k)
    {
        if (o == null) return "";
        JsonNode n = o[k];
        if (n is JsonValue jv && jv.TryGetValue<string>(out string s)) return s ?? "";
        return n?.ToString() ?? "";
    }

    private static double D(JsonNode o, string k, double def = 0)
    {
        if (o == null) return def;
        JsonNode n = o[k];
        if (n is JsonValue jv)
        {
            if (jv.TryGetValue<double>(out double d)) return d;
            if (jv.TryGetValue<long>(out long l)) return l;
            if (jv.TryGetValue<int>(out int i)) return i;
        }
        return def;
    }

    private static bool B(JsonNode o, string k, out bool val)
    {
        val = false;
        if (o is JsonObject obj && obj[k] is JsonValue jv && jv.TryGetValue<bool>(out val)) return true;
        val = false;
        return false;
    }

    public static DeviceInfo FromValue(JsonNode v)
    {
        if (v is not JsonObject o) return null;
        bool hasEditLock = B(o, "editLocked", out bool editLocked);
        var d = new DeviceInfo
        {
            Manufacturer = S(o, "manufacturer"),
            Model = S(o, "model"),
            Device = S(o, "device"),
            Android = S(o, "android"),
            Sdk = (int)D(o, "sdk"),
            Width = (int)D(o, "width"),
            Height = (int)D(o, "height"),
            DensityDpi = (int)D(o, "densityDpi"),
            Density = D(o, "density"),
            EditLocked = editLocked,
            HasEditLock = hasEditLock,
        };
        if (d.Width <= 0 || d.Height <= 0) return null;
        return d;
    }
}

public sealed partial class MainForm : Form
{
    public Args A;
    public LayoutModel Layout;
    public DashSnapshot Sensors = new();
    public DataCache Data = new();
    public BridgeServer Bridge;
    public string BridgeError = "";
    public NetWorker Worker;
    public DeviceInfo Device;
    public GameList Games = new();
    public bool GamesLoading;
    public long GamesFetchedAt = -1000;
    public bool UpdateChecking, UpdateChecked, UpdateAvailable;
    public bool UpdateDownloading, UpdateInstalling;
    public double UpdateDownloadProgress;
    public string UpdateInstallError = "";
    public bool UpdateAutoInstallSupported => UpdateInstaller.IsInstalledCopy();
    public string UpdateCurrentVersion = UpdateChecker.CurrentVersion();
    public string UpdateLatestVersion = "", UpdateReleaseUrl = "", UpdateStatusText = "";

    public string DataDir = "", CachePath = "", BridgeDir = "";
    public bool HadCache;
    public string HostEffective = "";
    public bool AllowDiscover;
    public string IpDraft = "", MacDraft = "", MacErr = "";
    public string FindStatusText = "";
    public bool FindStatusOk, FindPending;
    public string TestStatusText = "";
    public bool TestStatusOk, TestPending;
    public string EditPid = "", CardsPageId = "";
    public string PreviewPid = "auto";
    public string EditCardId = "";
    public bool EditorFromSettings;
    public int SettingsTab;
    public string ViewKind = "dashboard";
    public Image Wallpaper;
    public bool MaterialDark;

    private TopBar _topBar;
    private DashboardView _dash;
    private SettingsView _settings;
    private CardEditorView _cardEditor;
    private Label _toast;
    private System.Windows.Forms.Timer _timer;
    private NotifyIcon _tray;
    private ContextMenuStrip _trayMenu;
    private bool _hidden, _closing, _trayBalloonShown;
    private double _toastUntil;
    private string _toastText = "";

    // Sync state
    public bool Initialized;
    private long _lastRev = -1;
    public bool Dirty;
    public long Gen;
    public double PushDue = -1;
    public bool PushInFlight;
    private string _pushedFp = "";
    private long _pushedGen;
    public bool AwaitingAck;
    public string PendingId = "";
    private double _awaitingSince;
    public int LastPushState;
    public string LastPushErr = "";
    private string _lastRemoteFp = "";
    private LayoutModel _deferredRemote;
    private string _deferredRemoteFp = "";
    private double _cacheDue = -1;
    private bool _applyingRemote;
    private string _deviceApplied = "";
    private float? _pendingAspect;
    private string _lastAutoProfile = "";
    private uint _discoverReq, _testReq;
    private bool _shotRequested, _shotDone;
    private double _exitDeadline = -1;
    private long _startMs;
    private bool _exiting;
    private int _lastClockSec = -1;
    private string _lastSyncText = "";
    private Color _lastSyncColor = Color.Empty;
    private string _lastPrevHost = "", _lastPrevSensors = "";
    private bool _tickBusy;

    // Layout undo/redo history
    private readonly List<string> _undoStack = new();
    private readonly List<string> _redoStack = new();
    private string _historyBaseline = "";
    private int _historySuspended;
    private bool _historyBusy;
    private const int HistoryLimit = 80;

    private static double Now => Environment.TickCount64 / 1000.0;

    public static void DebugLog(string msg)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HWMON_CS_DEBUG"))) return;
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "hwm-cs-debug.log"), $"{DateTime.Now:HH:mm:ss.fff} {msg}\n"); } catch { }
    }

    public MainForm(Args args)
    {
        A = args ?? new Args();
        MaterialDark = Theme.SystemDark();
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Text = Loc.T("Hardware Monitor — Companion");
        BackColor = Color.FromArgb(8, 14, 26);
        MinimumSize = new Size(1040, 680);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1440, 900);
        try
        {
            using Stream iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico");
            if (iconStream != null) Icon = new Icon(iconStream);
        }
        catch { }
        KeyPreview = true;

        // Data directory and cached layout
        DataDir = A.DataDir ?? ThemeExtra.DataDirDefault();
        CachePath = Path.Combine(DataDir, "layout-cache.json");
        BridgeDir = A.BridgeDataDir ?? BridgeServer.BridgeDataDirDefault();
        Diagnostics.Init(DataDir);
        Layout = Model.Defaults();
        HadCache = false;
        try
        {
            if (File.Exists(CachePath))
            {
                Layout = LayoutModel.FromJsonText(File.ReadAllText(CachePath));
                HadCache = true;
            }
        }
        catch { Layout = Model.Defaults(); HadCache = false; }
        Layout.Clamp();
        Loc.Apply(Layout.UiLanguage);
        LoadWallpaper();

        // Embedded sensor bridge
        string cliHostArg = Model.NormalizeAddress(A.BridgeHost ?? "");
        string cliHost;
        if (cliHostArg.Length > 0) cliHost = cliHostArg;
        else if (A.NoEmbedded) cliHost = "";
        else
        {
            string bdir = BridgeDir;
            int port = A.Port ?? LoadSavedPort(bdir);
            var srv = new BridgeServer(bdir, A.DemoSensors);
            srv.DemoGame = A.DemoGame ?? "";
            srv.WallpaperPath = ThemeExtra.WallpaperPath(DataDir);
            if (srv.Start(port))
            {
                string b = Model.NormalizeAddress(Layout.BridgeIp);
                if (b.Length == 0 || b.StartsWith("127.") || b.StartsWith("10.0.2.2") || b.StartsWith("localhost"))
                    Layout.BridgeIp = BridgeServer.PrimaryIp() + ":" + port;
                Bridge = srv;
                Diagnostics.Write("Bridge started on port " + port);
                cliHost = "127.0.0.1:" + port;
            }
            else
            {
                BridgeError = srv.ServerError;
                Diagnostics.Write("Bridge failed: " + BridgeError);
                try { srv.Stop(); } catch { }
                cliHost = "";
            }
        }
        string host;
        if (cliHost.Length > 0) { host = cliHost; AllowDiscover = false; }
        else
        {
            string b = Model.NormalizeAddress(Layout.BridgeIp);
            if (b.Length == 0) { host = ""; AllowDiscover = true; }
            else { host = b; AllowDiscover = true; }
        }
        HostEffective = host;
        IpDraft = Layout.BridgeIp;
        MacDraft = Layout.WolMac;
        _lastPrevHost = host;
        Worker = new NetWorker();
        Worker.Start(host, AllowDiscover, Layout.RefreshMs);

        // CLI view options
        if (A.PreviewProfileIdx.HasValue && A.PreviewProfileIdx.Value >= 0 && A.PreviewProfileIdx.Value < Layout.Profiles.Count)
            PreviewPid = Layout.Profiles[A.PreviewProfileIdx.Value].Id;
        if (A.EditProfileIdx.HasValue && A.EditProfileIdx.Value >= 0 && A.EditProfileIdx.Value < Layout.Profiles.Count)
            EditPid = Layout.Profiles[A.EditProfileIdx.Value].Id;
        if (A.SettingsTab.HasValue)
        {
            SettingsTab = Math.Clamp(A.SettingsTab.Value, 0, 4);
            ViewKind = "settings";
        }
        if (A.CardIdx.HasValue)
        {
            List<CardSpec> cards = Layout.CardsOf(ProfileIndexOpt());
            if (A.CardIdx.Value >= 0 && A.CardIdx.Value < cards.Count)
            {
                EditCardId = cards[A.CardIdx.Value].Id;
                ViewKind = "card";
                EditorFromSettings = A.SettingsTab.HasValue;
            }
        }
        if (A.ScreenshotSize.HasValue)
        {
            ClientSize = new Size(A.ScreenshotSize.Value.w, A.ScreenshotSize.Value.h);
            MinimumSize = new Size(Math.Min(1040, A.ScreenshotSize.Value.w), Math.Min(680, A.ScreenshotSize.Value.h));
        }

        // UI
        _topBar = new TopBar();
        _topBar.DashboardClicked += ShowDashboard;
        _topBar.SettingsClicked += () => ShowSettings(SettingsTab);
        _topBar.StatusClicked += ShowStatusPopup;
        _topBar.PreviewChanged += pid => { PreviewPid = pid; RefreshUi(); };
        _topBar.UndoClicked += Undo;
        _topBar.RedoClicked += Redo;
        Controls.Add(_topBar);

        _dash = new DashboardView { Dock = DockStyle.Fill, Visible = false };
        _dash.CardEditRequested += id => OpenCardEditor(id, false);
        _dash.OpenSettingsRequested += () => ShowSettings(2);
        _dash.ToggleMinMax += sensorId =>
        {
            bool cur = Layout.MinmaxToggles.TryGetValue(sensorId, out bool v) && v;
            Layout.MinmaxToggles[sensorId] = !cur;
            MarkEdited();
        };
        _dash.LayoutEdited += () => MarkEdited();
        _dash.SensorOptionsRequested += (card, sensor, block) => OpenSensorPopup(card, sensor, block);
        _dash.ChartOptionsRequested += (card, chart) => OpenChartPopup(card, chart);
        _dash.ReorderCard += (pageId, from, to) => { ReorderCard(ProfileIndexOpt(), pageId, from, to); StructureChanged(); };
        _dash.RemoveCard += cardId =>
        {
            Layout.CardsOf(ProfileIndexOpt()).RemoveAll(c => c.Id == cardId);
            StructureChanged();
        };
        _dash.PreviewChanged += () => RefreshUi();
        Controls.Add(_dash);
        _dash.BringToFront();

        _toast = new Label
        {
            AutoSize = false, Visible = false, TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Padding = new Padding(14, 0, 14, 0),
            Height = 36,
        };
        Controls.Add(_toast);
        _toast.BringToFront();

        // Tray icon
        SetupTray();

        _timer = new System.Windows.Forms.Timer { Interval = 120 };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();
        _startMs = Environment.TickCount64;

        Resize += (_, _) => PositionToast();
        Shown += (_, _) =>
        {
            if (_pendingAspect.HasValue)
            {
                float asp = _pendingAspect.Value;
                _pendingAspect = null;
                ResizeForAspect(asp);
            }
            RefreshUi(true, true);
            if (A.Screenshot == null && !A.ExitAfterMs.HasValue)
            {
                if (A.StartInTray)
                {
                    Diagnostics.Write("Started in the tray");
                    HideToTray();
                }
                CheckForUpdates(false);
            }
        };
        FormClosing += OnFormClosing;
        _historyBaseline = Layout.ToJsonString(false);
    }

    private static int LoadSavedPort(string bdir)
    {
        try
        {
            string p = Path.Combine(bdir, "port.txt");
            if (File.Exists(p) && int.TryParse(File.ReadAllText(p).Trim(), out int port) && port >= 1 && port <= 65535) return port;
        }
        catch { }
        return 8765;
    }

    public void LoadWallpaper()
    {
        try
        {
            string wp = ThemeExtra.WallpaperPath(DataDir);
            if (File.Exists(wp))
            {
                using var fs = new FileStream(wp, FileMode.Open, FileAccess.Read);
                using var img = Image.FromStream(fs);
                Wallpaper = new Bitmap(img);
            }
            else Wallpaper = null;
        }
        catch { Wallpaper = null; }
    }

    public int? ProfileIndexOpt()
    {
        if (string.IsNullOrEmpty(EditPid)) return null;
        return Layout.ProfileIndex(EditPid);
    }

    // ── Tray ─────────────────────────────────────────────────────────────────

    private void SetupTray()
    {
        try
        {
            Icon icon = Icon;
            using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
                if (s != null) icon = new Icon(s);
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Items.Add(Loc.T("Open Hardware Monitor"), null, (_, _) => ShowFromTray());
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(Loc.T("Exit"), null, (_, _) => QuitNow());
            _tray = new NotifyIcon
            {
                Icon = icon,
                Text = Loc.T("Hardware Monitor — sensor bridge"),
                ContextMenuStrip = _trayMenu,
                Visible = true,
            };
            _tray.DoubleClick += (_, _) => ShowFromTray();
        }
        catch { _tray = null; }
    }

    private void HideToTray()
    {
        if (_hidden) return;
        _hidden = true;
        Worker.SetPaused(true);
        Hide();
        if (_tray != null && !_trayBalloonShown)
        {
            _trayBalloonShown = true;
            _tray.ShowBalloonTip(2500, "Hardware Monitor", Loc.T("Still running in the tray. The sensor bridge keeps serving your tablet."), ToolTipIcon.Info);
        }
    }

    public void ShowFromTray()
    {
        if (!_hidden)
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            return;
        }
        _hidden = false;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        Worker.SetPaused(false);
        RefreshUi(true, false);
    }

    public void QuitNow()
    {
        if (_closing) return;
        _closing = true;
        _exiting = true;
        try { SaveCacheNow(); } catch { }
        try { _timer?.Stop(); } catch { }
        try { Worker?.Stop(); } catch { }
        try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; } } catch { }
        try { Bridge?.Stop(); } catch { }
        Close();
        Application.Exit();
    }

    private void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        if (!_closing && _tray != null && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        try { SaveCacheNow(); } catch { }
        try { Worker?.Stop(); } catch { }
        try { if (_tray != null) { _tray.Visible = false; } } catch { }
        try { Bridge?.Stop(); } catch { }
    }

    // ── View switching ───────────────────────────────────────────────────────

    public void RefreshUi(bool rebuildSettings = false, bool rebuildEditor = false)
    {
        bool dash = ViewKind == "dashboard";
        bool settings = ViewKind == "settings";
        bool card = ViewKind == "card";

        _dash.Visible = dash;
        if (dash)
        {
            _dash.Layout = Layout;
            _dash.Sensors = Sensors;
            _dash.Data = Data;
            _dash.PreviewPid = PreviewPid;
            _dash.Wallpaper = Wallpaper;
            _dash.MaterialDark = MaterialDark;
            _dash.Invalidate();
        }
        if (settings)
        {
            bool created = _settings == null;
            if (created)
            {
                _settings = new SettingsView(this) { Dock = DockStyle.Fill };
                Controls.Add(_settings);
            }
            _settings.Visible = true;
            _settings.BringToFront();
            if (created || rebuildSettings) _settings.Rebuild();
        }
        else if (_settings != null) _settings.Visible = false;

        if (card)
        {
            if (_cardEditor == null)
            {
                _cardEditor = new CardEditorView(this) { Dock = DockStyle.Fill };
                Controls.Add(_cardEditor);
            }
            _cardEditor.Visible = true;
            _cardEditor.BringToFront();
            if (rebuildEditor || _cardEditor.CardId != EditCardId) _cardEditor.Open(EditCardId, EditPid, true);
            else _cardEditor.SyncLive();
        }
        else if (_cardEditor != null) _cardEditor.Visible = false;

        UpdateTopBar(true);
        Color bg = Theme.BuildPalette(Layout, null, MaterialDark).Bg;
        if (BackColor != bg) BackColor = bg;
        PositionToast();
    }

    public void UpdateTopBar(bool force = false)
    {
        Pal pal = Theme.BuildPalette(Layout, null, MaterialDark);
        _topBar.Pal = pal;
        if (_topBar.ViewKind != ViewKind) _topBar.ViewKind = ViewKind;
        if (_topBar.Width != ClientSize.Width) _topBar.Width = ClientSize.Width;
        var (stext, scol) = SyncStatus(pal);
        if (force || stext != _lastSyncText || scol != _lastSyncColor)
        {
            _lastSyncText = stext;
            _lastSyncColor = scol;
            _topBar.SyncText = stext;
            _topBar.SyncColor = scol;
            _topBar.Invalidate();
        }
        string host = string.IsNullOrEmpty(HostEffective) ? Loc.T("searching…") : HostEffective;
        string sens = Sensors.Connected ? $"{Sensors.Catalog.Count} {Loc.T("sensors")} · {Sensors.LatencyMs} ms" : "";
        if (force || host != _lastPrevHost || sens != _lastPrevSensors)
        {
            _lastPrevHost = host;
            _lastPrevSensors = sens;
            _topBar.HostText = host;
            _topBar.SensorText = sens;
            _topBar.Invalidate();
        }
        var kb = new StringBuilder();
        foreach (Profile p in Layout.Profiles) kb.Append(p.Id).Append('\u001f').Append(p.Name).Append('\u001e');
        string pkey = kb.ToString();
        if (force || pkey != _previewOptsKey)
        {
            _previewOptsKey = pkey;
            var opts = new List<(string, string)> { (Loc.T("Auto (running game)"), "auto"), (Loc.T("Main dashboard"), "") };
            foreach (Profile p in Layout.Profiles) opts.Add((Loc.T("Profile: ") + DashCanvas.CleanText(p.Name), p.Id));
            _topBar.PreviewOptions = opts;
            _topBar.Invalidate();
        }
        if (_topBar.PreviewPid != PreviewPid) { _topBar.PreviewPid = PreviewPid; _topBar.Invalidate(); }
    }

    private string _previewOptsKey = "";
    private double _lastSettingsTick = -10;

    public void ShowDashboard()
    {
        if (_deferredRemote != null)
        {
            ApplyRemote(_deferredRemote, _deferredRemoteFp);
            _deferredRemote = null;
        }
        ViewKind = "dashboard";
        RefreshUi();
    }

    public void ShowSettings(int tab)
    {
        int nextTab = Math.Clamp(tab, 0, 4);
        bool sameView = ViewKind == "settings" && SettingsTab == nextTab && _settings != null && _settings.Visible;
        SettingsTab = nextTab;
        ViewKind = "settings";
        RefreshUi(!sameView, false);
    }

    public void OpenCardEditor(string cardId, bool fromSettings)
    {
        List<CardSpec> cards = Layout.CardsOf(ProfileIndexOpt());
        if (!cards.Any(c => c.Id == cardId))
        {
            Toast(Loc.T("Card not found"));
            return;
        }
        EditCardId = cardId;
        EditorFromSettings = fromSettings;
        ViewKind = "card";
        RefreshUi(false, true);
        if (_cardEditor != null)
        {
            _cardEditor.Visible = true;
            _cardEditor.BringToFront();
            _cardEditor.Open(EditCardId, EditPid);
        }
    }

    public void BackFromEditor()
    {
        if (EditorFromSettings) ShowSettings(2);
        else ShowDashboard();
    }

    // ── Dashboard block popups ───────────────────────────────────────────────

    public int? ShownPalettePid()
    {
        if (PreviewPid == "") return null;
        if (PreviewPid == "auto")
        {
            Profile m = Layout.MatchProfile(Sensors != null ? Sensors.Game : "");
            return m == null ? null : Layout.ProfileIndex(m.Id);
        }
        int? pi = Layout.ProfileIndex(PreviewPid);
        return pi >= 0 ? pi : null;
    }

    public void OpenSensorPopup(CardSpec card, SensorSpec sensor, BlockHit block)
    {
        if (card == null || sensor == null) return;
        _historySuspended++;
        try
        {
            if (!sensor.HasBlock && block != null) { sensor.SetBlock(block.Fx, block.Fy, block.Fw, block.Fh); Model.ClampBlock(sensor); }
            try
            {
                using var dlg = new SensorPopupForm(this, ShownPalettePid(), card, sensor);
                dlg.ShowDialog(this);
            }
            catch (Exception ex)
            {
                Diagnostics.Write("Sensor popup error: " + ex);
                Toast(Loc.T("Could not open sensor options: ") + ex.Message);
            }
        }
        finally { _historySuspended--; }
        MarkEdited();
        _dash.Invalidate();
    }

    public void OpenChartPopup(CardSpec card, ChartSpec chart)
    {
        if (card == null || chart == null) return;
        _historySuspended++;
        try
        {
            try
            {
                using var dlg = new ChartPopupForm(this, ShownPalettePid(), card, chart);
                dlg.ShowDialog(this);
            }
            catch (Exception ex)
            {
                Diagnostics.Write("Chart popup error: " + ex);
                Toast(Loc.T("Could not open chart options: ") + ex.Message);
            }
        }
        finally { _historySuspended--; }
        MarkEdited();
        _dash.Invalidate();
    }

    // ── Card splitting ───────────────────────────────────────────────────────

    private List<CardSpec> CardsForProfile(string profileId)
    {
        if (string.IsNullOrEmpty(profileId)) return Layout.Cards;
        int pi = Layout.ProfileIndex(profileId) ?? -1;
        return pi >= 0 && pi < Layout.Profiles.Count ? Layout.Profiles[pi].Cards : null;
    }

    private string ShownProfileId()
    {
        if (ViewKind == "dashboard")
        {
            if (PreviewPid == "") return "";
            if (PreviewPid == "auto") return Layout.MatchProfile(Sensors != null ? Sensors.Game : "")?.Id ?? "";
            return PreviewPid;
        }
        return EditPid ?? "";
    }

    // ── Update check ─────────────────────────────────────────────────────────

    public void CheckForUpdates(bool manual)
    {
        if (UpdateChecking || UpdateDownloading || UpdateInstalling) return;
        UpdateChecking = true;
        UpdateStatusText = "";
        UpdateInstallError = "";
        _settings?.RefreshUpdateStatus();
        Task.Run(async () =>
        {
            UpdateCheckResult res = await UpdateChecker.CheckAsync().ConfigureAwait(false);
            try { BeginInvoke(new Action(() => ApplyUpdateResult(res, manual))); } catch { }
        });
    }

    private void ApplyUpdateResult(UpdateCheckResult res, bool manual)
    {
        UpdateChecking = false;
        UpdateChecked = res.Ok;
        UpdateAvailable = res.Ok && res.UpdateAvailable;
        UpdateLatestVersion = res.LatestVersion ?? "";
        UpdateReleaseUrl = res.ReleaseUrl ?? "";
        UpdateStatusText = res.Ok ? "" : (res.Error ?? "error");
        UpdateDownloading = false;
        UpdateInstalling = false;
        UpdateDownloadProgress = 0;
        UpdateInstallError = "";
        Diagnostics.Write(res.Ok
            ? "Update check: available=" + UpdateAvailable + " latest=" + UpdateLatestVersion
            : "Update check failed: " + UpdateStatusText);
        _settings?.RefreshUpdateStatus();
        if (UpdateAvailable)
        {
            if (UpdateAutoInstallSupported && !string.IsNullOrEmpty(res.InstallerUrl)) BeginUpdateInstall(res);
            else Toast(Loc.T("Update available: ") + "v" + UpdateLatestVersion);
        }
        else if (manual) Toast(res.Ok ? Loc.T("You have the latest version.") : Loc.T("Could not check for updates."));
    }

    private void BeginUpdateInstall(UpdateCheckResult res)
    {
        if (UpdateDownloading || UpdateInstalling) return;
        UpdateDownloading = true;
        UpdateDownloadProgress = 0;
        UpdateInstallError = "";
        Diagnostics.Write("Update download started v" + UpdateLatestVersion);
        _settings?.RefreshUpdateStatus();
        Toast(Loc.T("Downloading update…"));
        int lastPct = -1;
        var progress = new Progress<(long done, long total)>(p =>
        {
            double f = p.total > 0 ? (double)p.done / p.total : 0;
            UpdateDownloadProgress = Math.Clamp(f, 0.0, 1.0);
            int pct = (int)Math.Round(UpdateDownloadProgress * 100);
            if (pct != lastPct)
            {
                lastPct = pct;
                _settings?.RefreshUpdateStatus();
            }
        });
        IProgress<(long done, long total)> reporter = progress;
        Task.Run(async () =>
        {
            try
            {
                string path = await UpdateInstaller.DownloadAsync(res, (done, total) => reporter.Report((done, total))).ConfigureAwait(false);
                try { BeginInvoke(new Action(() => OnUpdateDownloaded(res, path))); } catch { }
            }
            catch (Exception ex)
            {
                string msg = ex.Message;
                try { BeginInvoke(new Action(() => OnUpdateFailed(msg))); } catch { }
            }
        });
    }

    private void OnUpdateDownloaded(UpdateCheckResult res, string path)
    {
        UpdateDownloading = false;
        UpdateDownloadProgress = 1;
        UpdateInstalling = true;
        UpdateInstallError = "";
        _settings?.RefreshUpdateStatus();
        Toast(Loc.T("Installing update…"));
        Diagnostics.Write("Installing update v" + res.LatestVersion);
        try
        {
            UpdateInstaller.LaunchApplyAndExit(path);
            QuitNow();
        }
        catch (Exception ex)
        {
            OnUpdateFailed(ex.Message);
        }
    }

    private void OnUpdateFailed(string msg)
    {
        UpdateDownloading = false;
        UpdateInstalling = false;
        UpdateInstallError = string.IsNullOrWhiteSpace(msg) ? "error" : msg.Trim();
        Diagnostics.Write("Update failed: " + UpdateInstallError);
        _settings?.RefreshUpdateStatus();
        string shortMsg = UpdateInstallError.Length > 120 ? UpdateInstallError.Substring(0, 120) + "…" : UpdateInstallError;
        Toast(Loc.T("Update failed: ") + shortMsg);
    }

    public void OpenReleasePage()
    {
        string url = UpdateReleaseUrl.Length > 0 ? UpdateReleaseUrl : UpdateChecker.ReleasesUrl;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    public void OpenProblemReport()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/sLimbutin/HardwareMonitor-Dashboard/issues/new") { UseShellExecute = true }); } catch { }
    }

    // ── Edits, cache, push ───────────────────────────────────────────────────

    private string _hostSafe() => HostEffective;

    public void MarkEdited(bool structure = false, bool recordHistory = true)
    {
        if (_applyingRemote) return;
        Layout.Clamp();
        Dirty = true;
        Gen++;
        double now = Now;
        if (Initialized && Sensors.Connected) PushDue = now + 0.25;
        _cacheDue = now + 0.6;
        if (recordHistory)
        {
            if (_historySuspended == 0 && !_historyBusy) CommitHistorySnapshot();
        }
        else if (_historySuspended == 0 && !_historyBusy)
        {
            _historyBaseline = Layout.ToJsonString(false);
        }
        UpdateTopBar();
        if (ViewKind == "dashboard")
        {
            _dash.Layout = Layout;
            _dash.Invalidate();
        }
        else if (ViewKind == "card" && _cardEditor != null) _cardEditor.SyncLive();
    }

    private void CommitHistorySnapshot()
    {
        string snap = Layout.ToJsonString(false);
        if (_historyBaseline.Length == 0) { _historyBaseline = snap; return; }
        if (snap == _historyBaseline) return;
        _undoStack.Add(_historyBaseline);
        if (_undoStack.Count > HistoryLimit) _undoStack.RemoveAt(0);
        _redoStack.Clear();
        _historyBaseline = snap;
    }

    private void ResetEditHistory(bool refresh = true)
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _historyBaseline = Layout != null ? Layout.ToJsonString(false) : "";
        if (refresh) UpdateTopBar(true);
    }

    public void Undo()
    {
        if (_historyBusy || _undoStack.Count == 0) return;
        string cur = Layout.ToJsonString(false);
        string prev = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _redoStack.Add(cur);
        ApplyHistorySnapshot(prev);
    }

    public void Redo()
    {
        if (_historyBusy || _redoStack.Count == 0) return;
        string cur = Layout.ToJsonString(false);
        string next = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _undoStack.Add(cur);
        ApplyHistorySnapshot(next);
    }

    private void ApplyHistorySnapshot(string snapshot)
    {
        _historyBusy = true;
        try
        {
            LayoutModel restored = LayoutModel.FromJsonText(snapshot);
            restored.Clamp();
            Layout = restored;
            Loc.Apply(Layout.UiLanguage);
            Text = Loc.T("Hardware Monitor — Companion");
            if (ViewKind == "card")
            {
                List<CardSpec> cards = Layout.CardsOf(ProfileIndexOpt());
                if (cards == null || !cards.Any(c => c.Id == EditCardId))
                {
                    ViewKind = "dashboard";
                    EditCardId = "";
                }
            }
            RefreshDrafts();
            if (_dash != null) _dash.ResetPreview();
            if (Worker != null) Worker.SetRefreshMs(Layout.RefreshMs);
            RefreshUi(true, true);
            MarkEdited(false, false);
        }
        finally { _historyBusy = false; }
        _historyBaseline = Layout.ToJsonString(false);
        UpdateTopBar(true);
    }

    public void StructureChanged()
    {
        MarkEdited(true);
        if (ViewKind == "settings" && _settings != null) _settings.Rebuild();
        UpdateTopBar();
    }

    public void SaveCacheNow()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(CachePath, Layout.ToJsonString(false));
        }
        catch { }
    }

    public bool RestoreLayoutSnapshot(string id, out string error)
    {
        error = "";
        if (Bridge == null)
        {
            error = Loc.T("The built-in bridge is not running on this PC.");
            return false;
        }
        if (!Bridge.RestoreLayoutSnapshot(id, out error)) return false;
        LayoutModel restored;
        try { restored = LayoutModel.FromJsonText(Bridge.CurrentLayoutJson()); }
        catch (Exception ex) { error = ex.Message; return false; }
        restored.Clamp();
        if (string.IsNullOrEmpty(restored.BridgeIp)) restored.BridgeIp = Layout.BridgeIp;
        _applyingRemote = true;
        try
        {
            Layout = restored;
            Layout.Clamp();
            Loc.Apply(Layout.UiLanguage);
            Text = Loc.T("Hardware Monitor — Companion");
            _lastRemoteFp = Layout.Fingerprint();
            _deferredRemote = null;
            SaveCacheNow();
            RefreshDrafts();
            if (_dash != null) _dash.ResetPreview();
            Worker.SetRefreshMs(Layout.RefreshMs);
        }
        finally { _applyingRemote = false; }
        Gen++;
        Dirty = false;
        PushDue = -1;
        AwaitingAck = false;
        PendingId = "";
        ResetEditHistory(false);
        RefreshUi(true, true);
        UpdateTopBar(true);
        Diagnostics.Write("Layout snapshot restored: " + id);
        Toast(Loc.T("Layout snapshot restored"));
        return true;
    }

    public void ReloadAfterRestore()
    {
        try
        {
            if (File.Exists(CachePath))
            {
                Layout = LayoutModel.FromJsonText(File.ReadAllText(CachePath));
                Layout.Clamp();
            }
        }
        catch { }
        try { LoadWallpaper(); } catch { }
        RefreshDrafts();
        try { Bridge?.ReloadFromDisk(); } catch { }
        if (_dash != null) _dash.ResetPreview();
        Worker.SetRefreshMs(Layout.RefreshMs);
        RefreshUi(true, true);
        ResetEditHistory(false);
        MarkEdited(false, false);
        UpdateTopBar(true);
        Diagnostics.Write("Backup restored");
    }

    private void RefreshDrafts()
    {
        IpDraft = Layout.BridgeIp;
        MacDraft = Layout.WolMac;
        MacErr = "";
    }

    private void ApplyRemote(LayoutModel remote, string fp)
    {
        _applyingRemote = true;
        try
        {
            Layout = remote;
            Layout.Clamp();
            _lastRemoteFp = fp;
            SaveCacheNow();
            RefreshDrafts();
            if (_dash != null) _dash.ResetPreview();
            Worker.SetRefreshMs(Layout.RefreshMs);
            RefreshUi(true, true);
            ResetEditHistory(false);
            UpdateTopBar(true);
        }
        finally { _applyingRemote = false; }
    }

    public void PushNow()
    {
        DebugLog($"PushNow gen={Gen} host={_hostSafe()}");
        PushDue = -1;
        Layout.Clamp();
        string fp = Layout.Fingerprint();
        _pushedFp = fp;
        _pushedGen = Gen;
        PushInFlight = true;
        var env = new JsonObject
        {
            ["target"] = "layout",
            ["layout"] = Layout.ToValue(),
            ["sentAt"] = Model.UnixMs(),
        };
        Worker.Push(env.ToJsonString(), _pushedGen);
    }

    public void ReorderCard(int? pid, string pageId, int from, int to)
    {
        List<CardSpec> cards = Layout.CardsOf(pid);
        List<int> slots = new();
        for (int i = 0; i < cards.Count; i++) if (cards[i].PageId == pageId) slots.Add(i);
        if (from < 0 || to < 0 || from >= slots.Count || to >= slots.Count || from == to) return;
        List<CardSpec> pageCards = slots.Select(i => Model.CloneCard(cards[i])).ToList();
        CardSpec moved = pageCards[from];
        pageCards.RemoveAt(from);
        pageCards.Insert(to, moved);
        for (int k = 0; k < slots.Count; k++) cards[slots[k]] = pageCards[k];
    }

    public (string text, Color color) SyncStatus() => SyncStatus(Theme.BuildPalette(Layout, null, MaterialDark));

    public (string text, Color color) SyncStatus(Pal pal)
    {
        double now = Now;
        if (Initialized && !Sensors.Connected) return (Loc.T("Bridge offline"), pal.Danger);
        if (!Initialized) return (Loc.T("Connecting…"), pal.Muted);
        if (LastPushState == 3) return (Loc.T("Bridge offline"), pal.Danger);
        if (PushInFlight || PushDue >= 0 || (Dirty && !AwaitingAck)) return (Loc.T("Saving…"), pal.Warning);
        if (AwaitingAck)
        {
            if (now - _awaitingSince < 1.2) return (Loc.T("Sending…"), pal.Warning);
            return (Loc.T("Tablet offline · pending"), pal.Warning);
        }
        return (Loc.T("Synced"), pal.Success);
    }

    // ── Connection tab operations ────────────────────────────────────────────

    public void StartDiscover()
    {
        _discoverReq++;
        FindPending = true;
        FindStatusText = "";
        FindStatusOk = false;
        Worker.Discover(2600, _discoverReq);
        UpdateTopBar();
    }

    public void SaveAndTest(string draft)
    {
        string addr = Model.NormalizeAddress(draft);
        if (addr.Length == 0)
        {
            TestPending = false;
            TestStatusText = Loc.T("Enter the bridge address first.");
            TestStatusOk = false;
            return;
        }
        Layout.BridgeIp = addr;
        IpDraft = addr;
        MarkEdited();
        _testReq++;
        TestPending = true;
        TestStatusText = "";
        TestStatusOk = false;
        if (A.BridgeHost == null)
        {
            AllowDiscover = true;
            Worker.SetHost(addr, true);
        }
        Worker.Test(addr, _testReq);
    }

    public void RequestGames()
    {
        if (GamesLoading) return;
        GamesLoading = true;
        Worker.FetchGames();
    }

    // ── Events ───────────────────────────────────────────────────────────────

    private void DrainEvents()
    {
        int n = 0;
        while (Worker.Events.TryDequeue(out NetEvent ev) && n < 200)
        {
            n++;
            try { HandleEvent(ev); } catch { }
        }
        if (n > 0) UpdateTopBar();
    }

    private void HandleEvent(NetEvent ev)
    {
        double now = Now;
        switch (ev.Kind)
        {
            case NetEventKind.Sensors:
                {
                    bool wasConnected = Sensors.Connected;
                    Sensors = ev.Snapshot ?? new DashSnapshot();
                    if (Sensors.Connected)
                    {
                        Data.SampleLayout(Layout, Sensors, Model.UnixMs());
                        if (!wasConnected && Dirty && Initialized && !PushInFlight && PushDue < 0) PushDue = now + 0.2;
                        if (PreviewPid == "auto" && ViewKind == "dashboard")
                        {
                            Profile cur = Layout.MatchProfile(Sensors.Game);
                            string curId = cur != null ? cur.Id : "";
                            if (curId != _lastAutoProfile)
                            {
                                _lastAutoProfile = curId;
                                if (cur != null) Toast(Loc.T("Profile: ") + DashCanvas.CleanText(cur.Name));
                            }
                        }
                    }
                    if (ViewKind == "dashboard")
                    {
                        _dash.Layout = Layout;
                        _dash.Sensors = Sensors;
                        _dash.Data = Data;
                        _dash.Invalidate();
                    }
                    UpdateTopBar();
                }
                break;
            case NetEventKind.PushDone:
                DebugLog($"PushDone ok={ev.Ok} id={ev.Id} err={ev.Error} gen={ev.Gen}/{Gen}");
                PushInFlight = false;
                if (ev.Ok)
                {
                    AwaitingAck = true;
                    PendingId = ev.Id;
                    LastPushState = 1;
                    _awaitingSince = now;
                    LastPushErr = "";
                    _lastRemoteFp = _pushedFp;
                    if (ev.Gen == Gen) { Dirty = false; PushDue = -1; }
                    else if (Dirty) PushDue = now + 0.05;
                }
                else
                {
                    bool wasError = LastPushState == 3;
                    LastPushState = 3;
                    LastPushErr = string.IsNullOrEmpty(ev.Error) ? Loc.T("Bridge refused the layout") : ev.Error;
                    if (Initialized && !wasError) Toast(Loc.T("Could not send layout: ") + LastPushErr);
                    if (Initialized && Sensors.Connected && Dirty) PushDue = now + 2.0;
                    else PushDue = -1;
                }
                break;
            case NetEventKind.State:
                HandleState(ev.State, now);
                break;
            case NetEventKind.Games:
                Games = ev.GameList ?? new GameList();
                GamesLoading = false;
                GamesFetchedAt = Environment.TickCount64 / 1000;
                if (ViewKind == "settings") _settings?.OnGamesUpdated();
                break;
            case NetEventKind.Discovered:
                if (ev.Req != 0)
                {
                    if (ev.Req == _discoverReq)
                    {
                        FindPending = false;
                        if (!string.IsNullOrEmpty(ev.Host))
                        {
                            IpDraft = ev.Host;
                            FindStatusOk = true;
                            FindStatusText = Loc.T("Found bridge at ") + ev.Host + Loc.T(". Press Save & Test Connection to use it.");
                        }
                        else
                        {
                            FindStatusOk = false;
                            FindStatusText = Loc.T("No bridge found. Start the bridge on the PC or type the address manually.");
                        }
                        if (ViewKind == "settings") _settings?.RefreshConnectionFields();
                    }
                }
                else if (!string.IsNullOrEmpty(ev.Host))
                {
                    if (ev.Host != HostEffective)
                        Worker.SetHost(ev.Host, AllowDiscover);
                }
                break;
            case NetEventKind.TestDone:
                if (ev.Req == _testReq)
                {
                    TestPending = false;
                    if (ev.Ok)
                    {
                        TestStatusOk = true;
                        TestStatusText = $"Connected · {ev.Count} {Loc.T("sensors")} · {ev.LatencyMs} ms";
                    }
                    else
                    {
                        TestStatusOk = false;
                        TestStatusText = Loc.T("Connection failed: ") + (string.IsNullOrEmpty(ev.Error) ? Loc.T("no response") : ev.Error);
                    }
                    if (ViewKind == "settings") _settings?.RefreshConnectionFields();
                }
                break;
            case NetEventKind.HostChanged:
                HostEffective = ev.Host ?? "";
                break;
        }
    }

    private void HandleState(StateEvt st, double now)
    {
        if (st == null || !st.Ok) return;
        DebugLog($"State rev={st.Rev} lastRev={_lastRev} init={Initialized} hasLayout={st.Layout != null} pending={st.HasPending}:{st.PendingId} device={st.Device != null} dirty={Dirty} inFlight={PushInFlight} due={PushDue:0.00} ack={AwaitingAck}");
        JsonNode deviceVal = st.Device;
        if (!Initialized)
        {
            Initialized = true;
            if (st.Rev >= 0) _lastRev = st.Rev;
            if (st.Layout != null)
            {
                try
                {
                    LayoutModel remote = LayoutModel.FromRemoteValue(st.Layout);
                    remote.Clamp();
                    if (string.IsNullOrEmpty(remote.BridgeIp)) remote.BridgeIp = Layout.BridgeIp;
                    string remoteFp = remote.Fingerprint();
                    string localFp = Layout.Fingerprint();
                    if (HadCache && localFp != remoteFp)
                    {
                        _lastRemoteFp = remoteFp;
                        Dirty = true;
                        Gen++;
                        PushDue = now;
                    }
                    else
                    {
                        _applyingRemote = true;
                        try
                        {
                            Layout = remote;
                            Layout.Clamp();
                            _lastRemoteFp = Layout.Fingerprint();
                            SaveCacheNow();
                            RefreshDrafts();
                            if (_dash != null) _dash.ResetPreview();
                            Worker.SetRefreshMs(Layout.RefreshMs);
                        }
                        finally { _applyingRemote = false; }
                        if (ViewKind == "dashboard")
                        {
                            _dash.Layout = Layout;
                            _dash.Sensors = Sensors;
                            _dash.Data = Data;
                            _dash.Invalidate();
                        }
                        RefreshDrafts();
                        ResetEditHistory(false);
                        UpdateTopBar(true);
                    }
                }
                catch { }
            }
            else
            {
                // Bridge has no layout yet: send our local copy so the tablet gets it.
                Dirty = true;
                Gen++;
                PushDue = now;
            }
            if (st.HasPending && !string.IsNullOrEmpty(st.PendingId))
            {
                AwaitingAck = true;
                PendingId = st.PendingId;
                LastPushState = 1;
                _awaitingSince = now;
            }
            if (deviceVal != null) UpdateDevice(deviceVal);
            RefreshUi(ViewKind == "settings", false);
            return;
        }
        if (st.HasPending)
        {
            if (!string.IsNullOrEmpty(st.PendingId) && (!AwaitingAck || PendingId != st.PendingId))
            {
                AwaitingAck = true;
                PendingId = st.PendingId;
                LastPushState = 1;
                _awaitingSince = now;
            }
        }
        else if (AwaitingAck)
        {
            AwaitingAck = false;
            PendingId = "";
            if (LastPushState == 1) LastPushState = 2;
        }
        bool revChanged = false;
        if (st.Rev >= 0)
        {
            if (st.Rev != _lastRev) revChanged = true;
            _lastRev = st.Rev;
        }
        if (st.Layout != null && (revChanged || string.IsNullOrEmpty(_lastRemoteFp)))
        {
            try
            {
                LayoutModel remote = LayoutModel.FromRemoteValue(st.Layout);
                remote.Clamp();
                if (string.IsNullOrEmpty(remote.BridgeIp)) remote.BridgeIp = Layout.BridgeIp;
                string fp = remote.Fingerprint();
                string localFp = Layout.Fingerprint();
                if (fp == _lastRemoteFp) _deferredRemote = null;
                else if (fp == localFp) { _lastRemoteFp = fp; _deferredRemote = null; }
                else if (AwaitingAck || Dirty || PushDue >= 0 || PushInFlight) _lastRemoteFp = fp;
                else if (ViewKind == "dashboard") ApplyRemote(remote, fp);
                else { _deferredRemote = remote; _deferredRemoteFp = fp; }
            }
            catch { }
        }
        if (deviceVal != null) UpdateDevice(deviceVal);
        if (Dirty && !PushInFlight && PushDue < 0 && Sensors.Connected) PushDue = now + 0.25;
    }

    private void UpdateDevice(JsonNode v)
    {
        DeviceInfo d = DeviceInfo.FromValue(v);
        if (d == null) return;
        string fp = d.Fingerprint();
        if (fp != _deviceApplied)
        {
            _deviceApplied = fp;
            int w = Math.Clamp(d.Width, 640, 7680);
            int h = Math.Clamp(d.Height, 400, 5120);
            if (Layout.Width != w || Layout.Height != h)
            {
                Layout.Width = w;
                Layout.Height = h;
                MarkEdited(false, false);
            }
            if (!A.ScreenshotSize.HasValue && !A.ExitAfterMs.HasValue)
            {
                if (IsHandleCreated) ResizeForAspect(w / (float)Math.Max(h, 1));
                else _pendingAspect = w / (float)Math.Max(h, 1);
            }
            Toast(Loc.T("Tablet: ") + $"{d.DisplayName()} · {w} × {h}");
        }
        Device = d;
        if (ViewKind == "settings") _settings?.RefreshDeviceLabel();
    }

    private void ResizeForAspect(float aspect)
    {
        if (!float.IsFinite(aspect) || aspect < 0.2f) return;
        Rectangle mon = Screen.FromControl(this).WorkingArea;
        float top = 54f;
        float maxW = Math.Clamp(mon.Width - 120f, 1040f, 1500f);
        float maxH = Math.Max(mon.Height - 110f, 680f);
        float w = maxW;
        float h = w / aspect + top;
        if (h > maxH)
        {
            h = maxH;
            w = (h - top) * aspect;
        }
        float minW = Math.Min(1040f, Math.Max(mon.Width - 40f, 800f));
        if (w < minW)
        {
            w = minW;
            h = Math.Max(w / aspect + top, 680f);
        }
        int cw = (int)MathF.Round(w), ch = (int)MathF.Round(h);
        cw = Math.Min(cw, mon.Width - 20);
        ch = Math.Min(ch, mon.Height - 20);
        if (cw < 700 || ch < 500) return;
        try
        {
            ClientSize = new Size(cw, ch);
            int left = mon.X + Math.Max(0, (mon.Width - Width) / 2);
            int topPos = mon.Y + Math.Max(0, (mon.Height - Height) / 2);
            Location = new Point(left, topPos);
        }
        catch { }
    }

    // ── Timer ────────────────────────────────────────────────────────────────

    private void OnTick()
    {
        if (_tickBusy) return;
        _tickBusy = true;
        try
        {
            DrainEvents();
            double now = Now;
            if (!_hidden)
            {
                if (_cacheDue >= 0 && now >= _cacheDue) { SaveCacheNow(); _cacheDue = -1; }
                if (Initialized && PushDue >= 0 && now >= PushDue && !PushInFlight && Sensors.Connected) PushNow();
                UpdateTopBar();
                int sec = DateTime.Now.Second;
                if (sec != _lastClockSec)
                {
                    _lastClockSec = sec;
                    if (ViewKind == "dashboard") _dash.Invalidate();
                }
                if (ViewKind == "settings" && now - _lastSettingsTick >= 0.35)
                {
                    _lastSettingsTick = now;
                    _settings?.TickStatus();
                }
                if (ViewKind == "card" && _cardEditor != null) _cardEditor.TickLive();
                long elapsedMs = Environment.TickCount64 - _startMs;
                if (A.Screenshot != null && !_shotDone && elapsedMs >= A.ScreenshotDelayMs)
                {
                    _shotRequested = true;
                    try
                    {
                        CaptureScreenshot(A.Screenshot);
                    }
                    catch (Exception ex)
                    {
                        try { File.WriteAllText(Path.ChangeExtension(A.Screenshot, ".err.txt"), ex.ToString()); } catch { }
                    }
                    _shotDone = true;
                    if (!A.ExitAfterMs.HasValue) _exitDeadline = now + 0.3;
                }
                if (A.ExitAfterMs.HasValue && elapsedMs >= A.ExitAfterMs.Value && _exitDeadline < 0) _exitDeadline = now;
                if (_exitDeadline >= 0 && now >= _exitDeadline) QuitNow();
                if (_toast.Visible && now >= _toastUntil)
                {
                    _toast.Visible = false;
                }
            }
        }
        finally { _tickBusy = false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    private void CaptureScreenshot(string path)
    {
        DebugLog($"SHOT topbar={_topBar.Bounds} settings={(_settings == null ? "null" : _settings.Bounds.ToString())} card={(_cardEditor == null ? "null" : _cardEditor.Bounds.ToString())} dash={_dash.Bounds} client={ClientRectangle} z={string.Join(",", Controls.Cast<Control>().Select(c => c.GetType().Name + ":" + Controls.GetChildIndex(c)))} view={ViewKind}");
        int w = ClientSize.Width, h = ClientSize.Height;
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        // Render this window offscreen (no screen capture), then crop the client area.
        using var full = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        bool printed = false;
        try
        {
            using (var g = Graphics.FromImage(full))
            {
                IntPtr hdc = g.GetHdc();
                try { printed = PrintWindow(Handle, hdc, 2); }
                finally { g.ReleaseHdc(hdc); }
            }
        }
        catch { printed = false; }
        if (!printed) this.DrawToBitmap(full, new Rectangle(0, 0, Width, Height));
        Point co = PointToScreen(Point.Empty);
        int ox = Math.Clamp(co.X - Left, 0, Math.Max(0, Width - w));
        int oy = Math.Clamp(co.Y - Top, 0, Math.Max(0, Height - h));
        using (var g = Graphics.FromImage(bmp))
            g.DrawImage(full, new Rectangle(0, 0, w, h), new Rectangle(ox, oy, w, h), GraphicsUnit.Pixel);
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        bmp.Save(path, ImageFormat.Png);
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HWMON_CS_DEBUG")))
        {
            try
            {
                using var tb = new Bitmap(_topBar.Width, _topBar.Height);
                _topBar.DrawToBitmap(tb, new Rectangle(0, 0, _topBar.Width, _topBar.Height));
                tb.Save(Path.ChangeExtension(path, ".topbar.png"), ImageFormat.Png);
                DebugLog($"topbar size={_topBar.Size} loc={_topBar.Location} view={_topBar.ViewKind} visible={_topBar.Visible} ver={_topBar.Bounds}");
            }
            catch { }
        }
    }

    // ── Toast & status popup ─────────────────────────────────────────────────

    public void Toast(string text)
    {
        _toastText = text ?? "";
        _toastUntil = Now + 2.8;
        _toast.Cursor = Cursors.Default;
        Pal pal = Theme.BuildPalette(Layout, null, MaterialDark);
        _toast.Text = _toastText;
        _toast.BackColor = Theme.Over(pal.SoftChip(), pal.Bg);
        _toast.ForeColor = pal.Text;
        _toast.Visible = true;
        PositionToast();
        _toast.BringToFront();
    }

    private void PositionToast()
    {
        if (_toast == null) return;
        _toast.Font = UiFonts.Get(12.5f, true);
        Size sz = TextRenderer.MeasureText(_toastText.Length > 0 ? _toastText : " ", _toast.Font);
        int w = Math.Min(Math.Max(sz.Width + 34, 80), Math.Max(100, ClientSize.Width - 40));
        _toast.Size = new Size(w, 36);
        _toast.Location = new Point((ClientSize.Width - w) / 2, Math.Max(60, ClientSize.Height - 54 - 36));
    }

    public void ShowStatusPopup()
    {
        Pal pal = Theme.BuildPalette(Layout, null, MaterialDark);
        string text;
        if (Bridge != null && Bridge.Running)
        {
            text = Bridge.StatusText();
            text += $"tablet_address={BridgeServer.PrimaryIp()}:{Bridge.Port}\n";
        }
        else
        {
            text = "Sensor bridge: not running\n" + (string.IsNullOrEmpty(BridgeError) ? "External host: " + HostEffective : BridgeError) + "\n";
        }
        text += $"editor_host={HostEffective}\n";
        if (Device != null) text += $"tablet_device={Device.DisplayName()} {Device.Width}x{Device.Height}\n";
        var popup = new Form
        {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false, TopMost = true, BackColor = pal.Card, ForeColor = pal.Text,
            AutoScaleMode = AutoScaleMode.None, Padding = new Padding(1),
            Size = new Size(460, 330),
        };
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill,
            BackColor = Theme.Mix(pal.Card, pal.Bg, 0.4f), ForeColor = pal.Text,
            Font = UiFonts.Mono(12.5f, false), ScrollBars = ScrollBars.Vertical, Text = text,
        };
        popup.Controls.Add(box);
        Point p = PointToScreen(new Point(Math.Max(16, ClientSize.Width - 500), 58));
        popup.Location = new Point(p.X, p.Y);
        popup.Deactivate += (_, _) => popup.Close();
        popup.Shown += (_, _) => { popup.Activate(); box.Focus(); };
        popup.Show(this);
    }

    public bool RerasterizeWallpaperFromPicker()
    {
        using var dlg = new OpenFileDialog
        {
            Title = Loc.T("Choose wallpaper photo"),
            Filter = Loc.T("Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp|All files|*.*"),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            Directory.CreateDirectory(DataDir);
            string dst = ThemeExtra.WallpaperPath(DataDir);
            ThemeExtra.SaveWallpaperFromFile(dlg.FileName, dst);
            LoadWallpaper();
            Layout.SetBgStyle(ProfileIndexOpt(), "image");
            MarkEdited();
            RefreshUi(false, false);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.T("Could not use that image: ") + ex.Message, "Hardware Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5 && ViewKind == "dashboard")
        {
            Worker.RefreshSensors();
            return true;
        }
        bool ctrl = (keyData & Keys.Control) != 0;
        bool shift = (keyData & Keys.Shift) != 0;
        Keys key = keyData & Keys.KeyCode;
        if (ctrl && key == Keys.Z && !shift)
        {
            Undo();
            return true;
        }
        if (ctrl && (key == Keys.Y || (key == Keys.Z && shift)))
        {
            Redo();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
