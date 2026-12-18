// Settings view: Connection, Appearance, Cards, Game Profiles, Import / Export.

using System.Globalization;
using HardwareMonitor.Bridge;

namespace HardwareMonitor;

public sealed class SettingsView : UserControl
{
    private readonly MainForm _app;
    private readonly Panel _headerPanel;
    private readonly Panel _tabPanel;
    private readonly Panel _content;
    private RectangleF _closeRect;
    private bool _closeHover;
    private readonly List<Button> _tabButtons = new();
    private bool _loading;
    private bool _hiddenLoading;
    private bool _inRebuild;
    private int _lastBuildWidth = -1;
    private int _lastTab = -1;

    // Connection tab references
    private Label _lblBridge1, _lblBridge2, _lblBridge3, _lblDevice;
    private InputBox _tbIp;
    private Label _lblFind, _lblTest;
    private InputBox _tbHiddenSearch;
    private Label _lblHiddenCount;
    private CheckList _clHidden;
    private readonly List<string> _hiddenShownIds = new();
    private int _hiddenCatalogCount = -1;
    private int _hiddenHiddenCount = -1;
    private string _hiddenFilter = "";
    private Label _lblMacErr;
    private Label _lblUpdate;
    private UiButton _btnOpenUpdate;
    private HeaderStylePreview _headerPreview;

    // Profiles tab references
    private Label _lblGames;
    private int _gamesCountShown = -1;
    private string _gamesTextShown = "";
    private bool _needGamesRebuild;

    private static readonly string[] TABS = { "Connection", "Appearance", "Cards", "Game Profiles", "Import / Export" };

    public SettingsView(MainForm app)
    {
        _app = app;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        _tabPanel = new Panel { Dock = DockStyle.Top, Height = 54 };
        _headerPanel = new Panel { Dock = DockStyle.Top, Height = 66 };
        _content = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        Controls.Add(_content);
        Controls.Add(_tabPanel);
        Controls.Add(_headerPanel);
        _headerPanel.Paint += PaintHeader;
        _headerPanel.MouseMove += (_, e) =>
        {
            bool over = _closeRect.Contains(e.Location);
            _headerPanel.Cursor = over ? Cursors.Hand : Cursors.Default;
            if (over != _closeHover) { _closeHover = over; _headerPanel.Invalidate(); }
        };
        _headerPanel.MouseLeave += (_, _) => { if (_closeHover) { _closeHover = false; _headerPanel.Invalidate(); } };
        _headerPanel.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left && _closeRect.Contains(e.Location)) _app.ShowDashboard(); };
        _headerPanel.Resize += (_, _) => _headerPanel.Invalidate();
        _tabPanel.Paint += PaintTabs;
        _tabPanel.MouseDown += TabMouseDown;
        _tabPanel.MouseMove += (_, e) =>
        {
            int idx = TabAt(e.X);
            _tabPanel.Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
        };
        _content.Resize += (_, _) =>
        {
            if (!_inRebuild && IsHandleCreated && Visible && _content.Width != _lastBuildWidth && _content.Width > 100)
            {
                int w = TargetWidth();
                if (Math.Abs(w - _lastBuildWidth) > 8) Rebuild();
            }
        };
    }

    private Pal P => Theme.BuildPalette(_app.Layout, _app.ProfileIndexOpt(), _app.MaterialDark);
    private int? Pid => _app.ProfileIndexOpt();

    private int TargetWidth() => Math.Clamp(_content.ClientSize.Width - 36, 640, 920);

    private string DashboardLabel()
    {
        int? pid = _app.ProfileIndexOpt();
        string dash = pid == null ? Loc.T("Main dashboard") : _app.Layout.ProfileName(pid);
        string pageId = _app.Layout.GetDefaultPageId(pid);
        string page = _app.Layout.FindPageName(pid, pageId);
        if (string.IsNullOrEmpty(page)) page = "Main";
        return dash + " · " + Loc.T("page: ") + Loc.T(page);
    }

    private void PaintHeader(object sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Pal p = P;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (var b = new SolidBrush(p.Bg)) g.FillRectangle(b, _headerPanel.ClientRectangle);
        using (var tb = new SolidBrush(p.Text))
        using (var f = new Font("Segoe UI", 22f, FontStyle.Bold, GraphicsUnit.Pixel))
            g.DrawString(Loc.T("Settings"), f, tb, 22f, 8f, (StringFormat)StringFormat.GenericTypographic.Clone());
        using (var sb = new SolidBrush(p.Muted))
        using (var sf = new Font("Segoe UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel))
            g.DrawString(DashboardLabel(), sf, sb, 24f, 40f, (StringFormat)StringFormat.GenericTypographic.Clone());
        using (var cf = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
        {
            var tsf = (StringFormat)StringFormat.GenericTypographic.Clone();
            tsf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            string closeLabel = Loc.T("Close");
            float tw = g.MeasureString(closeLabel, cf, 9999, tsf).Width + 32f;
            _closeRect = new RectangleF(_headerPanel.Width - 22f - tw, 17f, tw, 34f);
            using var path = DashCanvas.RoundPath(_closeRect, 10f);
            using (var fill = new SolidBrush(_closeHover ? Theme.Mix(p.SoftChip(), p.Text, 0.06f) : p.SoftChip())) g.FillPath(fill, path);
            using (var pen = new Pen(p.SoftChipBorder(), 1f)) g.DrawPath(pen, path);
            tsf.Alignment = StringAlignment.Center;
            tsf.LineAlignment = StringAlignment.Center;
            using var ctb = new SolidBrush(p.Text);
            g.DrawString(closeLabel, cf, ctb, _closeRect, tsf);
        }
    }

    private int TabAt(int x)
    {
        float xx = 18f;
        using Graphics g = CreateGraphics();
        using Font f = new Font("Segoe UI", 11.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        for (int i = 0; i < TABS.Length; i++)
        {
            float tw = g.MeasureString(Loc.T(TABS[i]), f, 9999, StringFormat.GenericTypographic).Width + 26;
            if (x >= xx && x <= xx + tw) return i;
            xx += tw + 6;
        }
        return -1;
    }

    private void PaintTabs(object sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Pal p = P;
        using (var b = new SolidBrush(p.Bg)) g.FillRectangle(b, _tabPanel.ClientRectangle);
        using var ln = new Pen(Theme.Mix(p.Card, p.Text, 0.09f), 1);
        g.DrawLine(ln, 0, _tabPanel.Height - 1, _tabPanel.Width, _tabPanel.Height - 1);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        float x = 18f;
        float cy = _tabPanel.Height / 2f;
        using Font f = new Font("Segoe UI", 11.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        for (int i = 0; i < TABS.Length; i++)
        {
            string t = Loc.T(TABS[i]);
            float tw = g.MeasureString(t, f, 9999, StringFormat.GenericTypographic).Width + 26;
            var r = new RectangleF(x, cy - 17, tw, 34);
            bool active = i == _app.SettingsTab;
            using (var path = DashCanvas.RoundPath(r, 10))
            {
                if (active)
                {
                    using var b = new SolidBrush(p.TonalBg()); g.FillPath(b, path);
                    using var pen = new Pen(p.TonalBorder(), 1); g.DrawPath(pen, path);
                }
                else
                {
                    using var b = new SolidBrush(Theme.Mix(p.Card, p.Text, 0.05f)); g.FillPath(b, path);
                }
            }
            using var tb = new SolidBrush(active ? p.Text : p.Muted);
            var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
            g.DrawString(t, f, tb, new RectangleF(r.X, r.Y, r.Width, r.Height), sf);
            x += tw + 6;
        }
    }

    private void TabMouseDown(object sender, MouseEventArgs e)
    {
        int idx = TabAt(e.X);
        if (idx >= 0 && idx != _app.SettingsTab && e.Button == MouseButtons.Left) _app.ShowSettings(idx);
    }

    // ── Control factories ────────────────────────────────────────────────────

    private static Color Mix(Color a, Color b, float t) => Theme.Mix(a, b, t);
    private const float FS = 1.12f;
    private static float S(float px) => px * FS;
    private Font F(float px, bool bold = false) => UiFonts.Get(S(px), bold);

    private Label MkLabel(string text, Color color, float px = 14f, bool bold = false, int maxWidth = 0)
    {
        var l = new Label
        {
            Text = Loc.T(text), AutoSize = true, ForeColor = color, BackColor = Color.Transparent,
            Font = F(px, bold),
            Margin = new Padding(0, 3, 0, 3),
        };
        if (maxWidth > 0) l.MaximumSize = new Size(maxWidth, 0);
        return l;
    }

    private UiButton MkBtn(string text, Action click, string kind = "secondary", int width = 0)
    {
        Pal p = P;
        string label = Loc.T(text);
        var b = new UiButton(label, p, kind) { Height = 34, Margin = new Padding(0, 3, 6, 3) };
        b.Font = F(12.5f, true);
        b.Width = width > 0 ? width : UiButton.Measure(label, b.Font);
        b.Click += (_, _) => { try { click(); } catch { } };
        return b;
    }

    private static string PresetLabel(string name)
    {
        string n = (name ?? "").Trim();
        int i = 0;
        while (i < n.Length && n[i] > 127) i++;
        return n.Substring(i).Trim();
    }

    private InputBox MkText(string value, int width = 300, string placeholder = "")
    {
        var t = new InputBox(value, P, width, Loc.T(placeholder)) { Height = 34, Margin = new Padding(0, 3, 0, 3) };
        t.Inner.Font = F(13.5f);
        return t;
    }

    private Dropdown MkCombo(string[] items, int selected, Action<int> changed, int width = 260)
    {
        var cb = new Dropdown(items.Select(Loc.T).ToArray(), selected, P, width) { Height = 34 };
        cb.Font = F(13.5f);
        cb.SelectedIndexChanged += (_, _) => { if (!_loading) changed(cb.SelectedIndex); };
        return cb;
    }

    private NumberBox MkNum(decimal val, decimal min, decimal max, decimal step, Action<decimal> changed, int width = 110)
    {
        var n = new NumberBox(val, min, max, step, P, width) { Height = 34 };
        n.Inner.Font = F(13.5f);
        n.ValueChanged += (_, _) => { if (!_loading) changed(n.Value); };
        return n;
    }

    private Toggle MkCheck(string text, bool val, Action<bool> changed)
    {
        var c = new Toggle(Loc.T(text), val, P) { Height = 26, Margin = new Padding(0, 3, 10, 3) };
        c.Font = F(13.5f);
        c.CheckedChanged += (_, _) => { if (!_loading) changed(c.Checked); };
        return c;
    }

    private ColorChip MkColorBtn(string hex, Action<string> changed)
    {
        var c = new ColorChip(hex, P, hx => { if (!_loading) changed(hx); }) { Margin = new Padding(0, 3, 6, 3) };
        c.Font = F(12.5f, true);
        return c;
    }

    private sealed class Sec
    {
        public Panel Panel;
        public TableLayoutPanel Stack;
        public int Width;
        public Pal P;
    }

    private Sec NewSection(string title, string desc, int y)
    {
        Pal p = P;
        int w = TargetWidth();
        int left = Math.Max(18, (_content.ClientSize.Width - w) / 2);
        var panel = new Panel { BackColor = p.Card, Location = new Point(left, y), Width = w, Padding = new Padding(16) };
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Location = new Point(16, 14), BackColor = p.Card, Margin = new Padding(0), Padding = new Padding(0),
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, w - 32));
        var s = new Sec { Panel = panel, Stack = stack, Width = w - 32, P = p };
        var lblT = MkLabel(title, p.Text, 16f, true);
        lblT.Margin = new Padding(0, 0, 0, 2);
        stack.Controls.Add(lblT);
        if (!string.IsNullOrEmpty(desc))
        {
            var lblD = MkLabel(desc, p.Muted, 12.5f, false, w - 36);
            lblD.Margin = new Padding(0, 0, 0, 8);
            stack.Controls.Add(lblD);
        }
        panel.Controls.Add(stack);
        _content.Controls.Add(panel);
        return s;
    }

    private void FinishSection(Sec s, ref int y)
    {
        int prefH = s.Stack.GetPreferredSize(new Size(s.Width, 0)).Height;
        s.Stack.Size = new Size(s.Width, prefH);
        s.Panel.Height = prefH + 30;
        y += s.Panel.Height + 12;
        _content.AutoScrollMinSize = new Size(Math.Max(TargetWidth() + 36, _content.ClientSize.Width), y + 8);
    }

    private void AddRow(Sec s, string label, Control c, int labelW = 250)
    {
        Pal p = s.P;
        var row = new Panel { Width = s.Width, Height = Math.Max(36, c.Height + 6), Margin = new Padding(0, 2, 0, 2), BackColor = p.Card };
        var l = new Label
        {
            Text = Loc.T(label), AutoSize = false, Width = labelW, Height = 34, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
            ForeColor = p.Text, BackColor = p.Card, Font = F(12.5f), Location = new Point(0, (row.Height - 34) / 2),
        };
        c.Location = new Point(labelW, Math.Max(0, (row.Height - c.Height) / 2));
        c.Width = Math.Min(c.Width, Math.Max(120, s.Width - labelW - 6));
        row.Controls.Add(l);
        row.Controls.Add(c);
        s.Stack.Controls.Add(row);
    }

    private void AddFlow(Sec s, params Control[] controls)
    {
        var fl = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Width = s.Width, BackColor = s.P.Card, Margin = new Padding(0, 4, 0, 2), Padding = new Padding(0),
        };
        foreach (Control c in controls) fl.Controls.Add(c);
        s.Stack.Controls.Add(fl);
    }

    private void AddPara(Sec s, string text, Color color, float px = 12.5f)
    {
        var l = MkLabel(text, color, px, false, s.Width - 8);
        l.Margin = new Padding(0, 2, 0, 2);
        s.Stack.Controls.Add(l);
    }

    private void AddDivider(Sec s)
    {
        var d = new Panel { Height = 1, Width = s.Width, BackColor = Mix(s.P.Card, s.P.Text, 0.10f), Margin = new Padding(0, 6, 0, 6) };
        s.Stack.Controls.Add(d);
    }

    // ── Build ────────────────────────────────────────────────────────────────

    public void Rebuild()
    {
        if (_inRebuild) return;
        _inRebuild = true;
        try
        {
            _loading = true;
            _lastBuildWidth = TargetWidth();
            int keepScroll = _lastTab == _app.SettingsTab ? Math.Max(0, -_content.AutoScrollPosition.Y) : 0;
            _lastTab = _app.SettingsTab;
            _content.SuspendLayout();
            foreach (Control c in _content.Controls.Cast<Control>().ToList()) c.Dispose();
            _content.Controls.Clear();
            _content.AutoScrollPosition = new Point(0, 0);
            _hiddenCatalogCount = -1;
            _hiddenHiddenCount = -1;
            _gamesCountShown = -1;
            _lblUpdate = null;
            _btnOpenUpdate = null;
            Pal p = P;
            BackColor = p.Bg;
            _content.BackColor = p.Bg;
            _tabPanel.BackColor = p.Bg;
            int y = 14;
            switch (_app.SettingsTab)
            {
                case 0: BuildConnection(ref y); break;
                case 1: BuildAppearance(ref y); break;
                case 2: BuildCards(ref y); break;
                case 3: BuildProfiles(ref y); break;
                default: BuildImportExport(ref y); break;
            }
            _content.ResumeLayout(true);
            if (keepScroll > 0) _content.AutoScrollPosition = new Point(0, keepScroll);
            _tabPanel.Invalidate();
            _headerPanel.Invalidate();
        }
        finally { _loading = false; _inRebuild = false; }
    }

    private void BuildConnection(ref int y)
    {
        Pal p = P;
        // 1. Bridge status
        {
            Sec s = NewSection("Sensor bridge (built in)", "The companion app reads the PC sensors and serves this editor and the tablet on your local network.", y);
            _lblBridge1 = MkLabel("", p.Success, 12.5f, true);
            _lblBridge2 = MkLabel("", p.Text, 12f);
            _lblBridge3 = MkLabel("", p.Muted, 11f);
            s.Stack.Controls.Add(_lblBridge1); s.Stack.Controls.Add(_lblBridge2); s.Stack.Controls.Add(_lblBridge3);
            FinishSection(s, ref y);
        }
        // 1b. Updates
        {
            Sec s = NewSection("Updates", "Check GitHub for a newer version of Hardware Monitor. On the installed app, a new version is downloaded, installed and started automatically.", y);
            _lblUpdate = MkLabel("", p.Text, 12.5f, false, s.Width - 8);
            s.Stack.Controls.Add(_lblUpdate);
            _btnOpenUpdate = MkBtn("Open release page", () => _app.OpenReleasePage(), "tonal");
            AddFlow(s,
                MkBtn("Check for updates", () => _app.CheckForUpdates(true), "primary"),
                _btnOpenUpdate);
            FinishSection(s, ref y);
        }
        // 2. Hidden sensors
        {
            Sec s = NewSection("Hidden sensors", "Clear a sensor to hide it from the editor and from the tablet. The choice is saved in hidden-sensors.json.", y);
            _tbHiddenSearch = MkText("", 300, "Search sensors…");
            _tbHiddenSearch.TextChanged += (_, _) => { _hiddenFilter = _tbHiddenSearch.Text.Trim().ToLowerInvariant(); _hiddenCatalogCount = -1; FillHiddenList(); };
            AddRow(s, "Search", _tbHiddenSearch);
            _lblHiddenCount = MkLabel("", p.Muted, 11.5f);
            s.Stack.Controls.Add(_lblHiddenCount);
            _clHidden = new CheckList(p, s.Width - 8, 230) { Margin = new Padding(0, 4, 0, 4) };
            _clHidden.Font = F(13f);
            _clHidden.ItemToggled += (idx, on) =>
            {
                if (_hiddenLoading || _app.Bridge == null) return;
                if (idx < 0 || idx >= _hiddenShownIds.Count) return;
                var ids = _app.Bridge.HiddenSensorsCopy();
                string id = _hiddenShownIds[idx];
                if (on) ids.Remove(id); else ids.Add(id);
                _app.Bridge.SetHiddenSensors(ids);
                _hiddenHiddenCount = -1;
            };
            s.Stack.Controls.Add(_clHidden);
            FinishSection(s, ref y);
        }
        // 3. Tablet device
        {
            Sec s = NewSection("Tablet device", "The Android app reports its model and screen when it connects. The layout canvas is set to the tablet resolution 1:1 and the window scales to match the tablet.", y);
            _lblDevice = MkLabel("", p.Text, 12.5f, false, s.Width - 8);
            s.Stack.Controls.Add(_lblDevice);
            FinishSection(s, ref y);
        }
        // 4. Tablet address
        {
            Sec s = NewSection("Tablet address (shared with the tablet)", "The local network address the tablet app uses to reach this PC. It is part of the layout sent to the tablet.", y);
            _tbIp = MkText(_app.IpDraft, 300, "127.0.0.1:8765");
            _tbIp.TextChanged += (_, _) =>
            {
                if (_loading) return;
                _app.IpDraft = _tbIp.Text;
                _app.Layout.BridgeIp = Model.NormalizeAddress(_tbIp.Text);
                _app.MarkEdited();
            };
            AddRow(s, "Bridge address (IP:port)", _tbIp);
            AddPara(s, "Enter only IP:port, for example 127.0.0.1:8765. Find bridge uses UDP discovery on port 48765 and fills this field.", p.Muted, 11f);
            _lblFind = MkLabel("", p.Muted, 12f, false, s.Width - 8);
            _lblTest = MkLabel("", p.Muted, 12f, false, s.Width - 8);
            s.Stack.Controls.Add(_lblFind); s.Stack.Controls.Add(_lblTest);
            AddFlow(s,
                MkBtn("Find bridge", () => _app.StartDiscover(), "tonal"),
                MkBtn("Save & Test Connection", () => _app.SaveAndTest(_tbIp.Text), "primary"));
            FinishSection(s, ref y);
        }
        // 5. Live updates
        {
            Sec s = NewSection("Live updates", null, y);
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = p.Card, Margin = new Padding(0) };
            flow.Controls.Add(FieldBox("Refresh interval (ms)", MkNum(_app.Layout.RefreshMs, 1000, 60000, 250, v => { _app.Layout.RefreshMs = (int)v; _app.Worker.SetRefreshMs(_app.Layout.RefreshMs); _app.MarkEdited(); }, 96)));
            flow.Controls.Add(FieldBox("Chart points", MkNum(_app.Layout.ChartMaxPoints, 5, 300, 1, v => { _app.Layout.ChartMaxPoints = (int)v; _app.MarkEdited(); }, 96)));
            int si = 0; double best = 1e9;
            for (int i = 0; i < Model.SMOOTHNESS.Length; i++)
            {
                double d = Math.Abs(Model.SMOOTHNESS[i] - _app.Layout.ChartTension);
                if (d < best) { best = d; si = i; }
            }
            flow.Controls.Add(FieldBox("Chart smoothness", MkCombo(Model.SMOOTHNESS_LABELS, si, i => { _app.Layout.ChartTension = Model.SMOOTHNESS[i]; _app.MarkEdited(); }, 160)));
            s.Stack.Controls.Add(flow);
            AddPara(s, "Refresh interval is how often the tablet asks the bridge for sensor readings. Chart points is how many samples a chart keeps.", p.Muted, 11f);
            FinishSection(s, ref y);
        }
        // 6. Screen & power
        {
            Sec s = NewSection("Screen & power", "These settings are shared by every dashboard and are also sent to the tablet.", y);
            AddCheckRow(s, "Screensaver", "Shows a large clock when the sensor app is unreachable, then wakes on touch.", _app.Layout.ScreensaverEnabled, v => { _app.Layout.ScreensaverEnabled = v; _app.MarkEdited(); });
            AddCheckRow(s, "Pixel shift", "Moves the screensaver clock a few pixels every minute to protect the screen.", _app.Layout.PixelShift, v => { _app.Layout.PixelShift = v; _app.MarkEdited(); });
            AddCheckRow(s, "Brightness schedule", "Uses a lower brightness during the night hours below.", _app.Layout.BrightnessScheduleEnabled, v => { _app.Layout.BrightnessScheduleEnabled = v; _app.MarkEdited(); });
            AddCheckRow(s, "Alert sound", "Beeps when a sensor value passes its alert limit (set on the sensor in the card editor).", _app.Layout.AlertSound, v => { _app.Layout.AlertSound = v; _app.MarkEdited(); });
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = p.Card, Margin = new Padding(0, 4, 0, 2) };
            flow.Controls.Add(FieldBox("Screensaver after (min)", MkNum(_app.Layout.ScreensaverDelayMin, 1, 120, 1, v => { _app.Layout.ScreensaverDelayMin = (int)v; _app.MarkEdited(); }, 90)));
            flow.Controls.Add(FieldBox("Active brightness (%)", MkNum(_app.Layout.ActiveBrightness, 1, 100, 1, v => { _app.Layout.ActiveBrightness = (int)v; _app.MarkEdited(); }, 90)));
            flow.Controls.Add(FieldBox("Screensaver brightness (%)", MkNum(_app.Layout.ScreensaverBrightness, 1, 100, 1, v => { _app.Layout.ScreensaverBrightness = (int)v; _app.MarkEdited(); }, 90)));
            s.Stack.Controls.Add(flow);
            var flow2 = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
            var tbStart = MkText(Model.FormatClock(_app.Layout.BrightnessScheduleStart), 90, "22:00");
            tbStart.MaxLength = 5;
            var tbEnd = MkText(Model.FormatClock(_app.Layout.BrightnessScheduleEnd), 90, "07:00");
            tbEnd.MaxLength = 5;
            void ParseStart() { int m = Model.ParseClock(tbStart.Text); if (m >= 0) { _app.Layout.BrightnessScheduleStart = m; _app.MarkEdited(); } }
            void ParseEnd() { int m = Model.ParseClock(tbEnd.Text); if (m >= 0) { _app.Layout.BrightnessScheduleEnd = m; _app.MarkEdited(); } }
            tbStart.TextChanged += (_, _) => { if (!_loading) ParseStart(); };
            tbEnd.TextChanged += (_, _) => { if (!_loading) ParseEnd(); };
            flow2.Controls.Add(FieldBox("Night starts (HH:MM)", tbStart));
            flow2.Controls.Add(FieldBox("Night ends (HH:MM)", tbEnd));
            flow2.Controls.Add(FieldBox("Night brightness (%)", MkNum(_app.Layout.BrightnessScheduleBrightness, 1, 100, 1, v => { _app.Layout.BrightnessScheduleBrightness = (int)v; _app.MarkEdited(); }, 90)));
            s.Stack.Controls.Add(flow2);
            AddPara(s, "Use 24-hour HH:MM times. The night range can cross midnight, for example 22:00 to 07:00.", p.Muted, 11f);
            FinishSection(s, ref y);
        }
        // 7. Kiosk & tablet
        {
            Sec s = NewSection("Kiosk & tablet", null, y);
            AddCheckRow(s, "Kiosk mode", "Locks the tablet dashboard: hides editor hints and disables card dragging. Touch and hold the clock to open Settings on the tablet.", _app.Layout.KioskMode, v => { _app.Layout.KioskMode = v; _app.MarkEdited(); });
            AddCheckRow(s, "Start on tablet boot", "Starts the dashboard when the tablet starts. Open the app once after boot if Android blocks auto-start.", _app.Layout.StartOnBoot, v => { _app.Layout.StartOnBoot = v; _app.MarkEdited(); });
            FinishSection(s, ref y);
        }
        // 8. Wake on LAN
        {
            Sec s = NewSection("Wake on LAN", "Wake PC button on the tablet and on this PC sends a magic packet to this MAC address.", y);
            var tbMac = MkText(_app.MacDraft, 300, "AA:BB:CC:DD:EE:FF");
            _lblMacErr = MkLabel(_app.MacErr, p.Danger, 11.5f, false, s.Width - 8);
            tbMac.TextChanged += (_, _) =>
            {
                if (_loading) return;
                string raw = tbMac.Text.Trim();
                _app.MacDraft = raw;
                if (raw.Length == 0) { _app.Layout.WolMac = ""; _app.MacErr = ""; _lblMacErr.Text = ""; _app.MarkEdited(); return; }
                string nm = Model.NormalizeMac(raw);
                if (nm.Length == 0) { _app.MacErr = Loc.T("Enter 12 hex digits, for example AA:BB:CC:DD:EE:FF."); _lblMacErr.Text = _app.MacErr; }
                else { _app.Layout.WolMac = nm; _app.MacErr = ""; _lblMacErr.Text = ""; _app.MarkEdited(); }
            };
            AddRow(s, "PC MAC address", tbMac);
            s.Stack.Controls.Add(_lblMacErr);
            string machine = Environment.GetEnvironmentVariable("COMPUTERNAME") ?? Loc.T("this PC");
            AddPara(s, Loc.T("Off computer: ") + machine + Loc.T(". The tablet must be on the same network for Wake on LAN."), p.Muted, 11f);
            FinishSection(s, ref y);
        }
        RefreshConnectionFields();
        FillHiddenList();
        RefreshDeviceLabel();
        RefreshUpdateStatus();
    }

    public void RefreshUpdateStatus()
    {
        if (_lblUpdate == null || _lblUpdate.IsDisposed) return;
        Pal p = P;
        string cur = "v" + _app.UpdateCurrentVersion;
        if (_app.UpdateChecking)
        {
            _lblUpdate.Text = Loc.T("Checking for updates…");
            _lblUpdate.ForeColor = p.Muted;
        }
        else if (_app.UpdateInstalling)
        {
            _lblUpdate.Text = Loc.T("Installing update…") + " v" + _app.UpdateLatestVersion + " · " + Loc.T("The app will restart.");
            _lblUpdate.ForeColor = p.Success;
        }
        else if (_app.UpdateDownloading)
        {
            int pct = (int)Math.Round(Math.Clamp(_app.UpdateDownloadProgress, 0.0, 1.0) * 100);
            _lblUpdate.Text = Loc.T("Downloading update…") + " v" + _app.UpdateLatestVersion + " · " + pct + "%";
            _lblUpdate.ForeColor = p.Success;
        }
        else if (_app.UpdateAvailable && _app.UpdateInstallError.Length > 0)
        {
            _lblUpdate.Text = Loc.T("Update failed: ") + _app.UpdateInstallError + " (" + Loc.T("current: ") + cur + ")";
            _lblUpdate.ForeColor = p.Danger;
        }
        else if (_app.UpdateAvailable)
        {
            _lblUpdate.Text = Loc.T("Update available: ") + "v" + _app.UpdateLatestVersion + " (" + Loc.T("current: ") + cur + ")";
            if (!_app.UpdateAutoInstallSupported) _lblUpdate.Text += " " + Loc.T("Open the release page to install it.");
            _lblUpdate.ForeColor = p.Success;
        }
        else if (_app.UpdateChecked)
        {
            _lblUpdate.Text = Loc.T("You have the latest version.") + " (" + cur + ")";
            _lblUpdate.ForeColor = p.Muted;
        }
        else if (_app.UpdateStatusText.Length > 0)
        {
            _lblUpdate.Text = Loc.T("Could not check for updates.") + " (" + _app.UpdateStatusText + ")";
            _lblUpdate.ForeColor = p.Danger;
        }
        else
        {
            _lblUpdate.Text = Loc.T("Current version: ") + cur;
            _lblUpdate.ForeColor = p.Muted;
        }
        if (_btnOpenUpdate != null && !_btnOpenUpdate.IsDisposed)
            _btnOpenUpdate.Enabled = _app.UpdateAvailable || _app.UpdateReleaseUrl.Length > 0;
    }

    private Control FieldBox(string label, Control c)
    {
        var p = new Panel { Width = c.Width + 8, Height = 60, Margin = new Padding(0, 0, 16, 0), BackColor = P.Card };
        var l = new Label { Text = Loc.T(label), AutoSize = false, Width = c.Width + 8, Height = 22, ForeColor = P.Muted, BackColor = P.Card, Font = F(11.5f, true), Location = new Point(0, 0) };
        c.Location = new Point(0, 24);
        p.Controls.Add(l);
        p.Controls.Add(c);
        return p;
    }

    private void AddCheckRow(Sec s, string label, string desc, bool val, Action<bool> changed)
    {
        Pal p = s.P;
        var panel = new Panel { Width = s.Width, Height = 48, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
        var cb = MkCheck(label, val, changed);
        cb.Location = new Point(0, 2);
        var l = new Label { Text = Loc.T(desc), AutoSize = false, Width = s.Width - 28, Height = 19, ForeColor = p.Muted, BackColor = p.Card, Font = F(11.5f), Location = new Point(26, 27) };
        panel.Controls.Add(cb);
        panel.Controls.Add(l);
        s.Stack.Controls.Add(panel);
    }

    // ── Connection helpers ───────────────────────────────────────────────────

    public void RefreshConnectionFields()
    {
        if (_loading) return;
        if (_tbIp != null && !_tbIp.Focused) _tbIp.Text = _app.IpDraft;
        Pal p = P;
        if (_lblFind != null)
        {
            if (_app.FindPending) { _lblFind.Text = Loc.T("Searching for the bridge…"); _lblFind.ForeColor = p.Muted; }
            else if (_app.FindStatusText.Length > 0) { _lblFind.Text = _app.FindStatusText; _lblFind.ForeColor = _app.FindStatusOk ? p.Success : p.Danger; }
            else _lblFind.Text = "";
        }
        if (_lblTest != null)
        {
            if (_app.TestPending) { _lblTest.Text = Loc.T("Testing connection…"); _lblTest.ForeColor = p.Muted; }
            else if (_app.TestStatusText.Length > 0) { _lblTest.Text = _app.TestStatusText; _lblTest.ForeColor = _app.TestStatusOk ? p.Success : p.Danger; }
            else _lblTest.Text = "";
        }
    }

    public void RefreshDeviceLabel()
    {
        if (_lblDevice == null) return;
        Pal p = P;
        DeviceInfo d = _app.Device;
        if (d != null)
        {
            string dpi = d.DensityDpi > 0 ? $" · {d.DensityDpi} dpi" : "";
            _lblDevice.Text = $"● {d.DisplayName()} · {d.Width} × {d.Height} · {d.AndroidText()}\n{Loc.T("Layout canvas: ")}{_app.Layout.Width} × {_app.Layout.Height}{dpi} {Loc.T("(matches the tablet screen)")}";
            _lblDevice.ForeColor = p.Success;
        }
        else
        {
            _lblDevice.Text = Loc.T("No tablet connected yet. Open the Android app and set this PC's address in its status pill.");
            _lblDevice.ForeColor = p.Muted;
        }
    }

    private void FillHiddenList()
    {
        if (_clHidden == null || _app.Bridge == null) return;
        _hiddenLoading = true;
        try
        {
            Pal p = P;
            var hidden = _app.Bridge.HiddenSensorsCopy();
            var catalog = _app.Bridge.SensorCatalogCopy()
                .GroupBy(s => s.Id).Select(g => g.First())
                .OrderBy(s => s.Group, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
            string q = _hiddenFilter;
            var shown = catalog.Where(s => q.Length == 0 || s.Group.ToLowerInvariant().Contains(q) || s.Name.ToLowerInvariant().Contains(q) || s.Unit.ToLowerInvariant().Contains(q)).ToList();
            _clHidden.BeginUpdate();
            _clHidden.Clear();
            _hiddenShownIds.Clear();
            foreach (SensorEntry s in shown)
            {
                string label = s.Unit.Length > 0 ? $"{s.Group.Trim()} · {s.Name} ({s.Unit})" : $"{s.Group.Trim()} · {s.Name}";
                _hiddenShownIds.Add(s.Id);
                _clHidden.Add(label, !hidden.Contains(s.Id));
            }
            _clHidden.EndUpdate();
            _lblHiddenCount.Text = $"{catalog.Count} {Loc.T("sensors")} · {hidden.Count} {Loc.T("hidden")} · {Loc.T("showing ")}{shown.Count}";
            _lblHiddenCount.ForeColor = p.Muted;
            _hiddenCatalogCount = catalog.Count;
            _hiddenHiddenCount = hidden.Count;
        }
        finally { _hiddenLoading = false; }
    }

    public void TickStatus()
    {
        if (!Visible) return;
        Pal p = P;
        if (_app.SettingsTab == 0)
        {
            if (_lblBridge1 != null)
            {
                if (_app.Bridge != null && _app.Bridge.Running)
                {
                    _lblBridge1.Text = $"● {Loc.T("Server running on port ")}{_app.Bridge.Port} · {Loc.T("sensors: ")}{_app.Bridge.Current().Count}";
                    _lblBridge1.ForeColor = p.Success;
                    _lblBridge2.Text = $"{Loc.T("Tablet address: ")}{BridgeServer.PrimaryIp()}:{_app.Bridge.Port}";
                    _lblBridge3.Text = $"{Loc.Status(_app.Bridge.NativeStatus)} · {Loc.Status(_app.Bridge.PawnioStatus)} · {Loc.Status(_app.Bridge.FpsStatus)}";
                }
                else
                {
                    string err = _app.BridgeError.Length > 0 ? _app.BridgeError : Loc.T("The sensor bridge is not running.");
                    _lblBridge1.Text = "● " + err;
                    _lblBridge1.ForeColor = p.Danger;
                    _lblBridge2.Text = "";
                    _lblBridge3.Text = "";
                }
            }
            if (_app.Bridge != null && _clHidden != null)
            {
                var hidden = _app.Bridge.HiddenSensorsCopy();
                int catCount = _app.Bridge.SensorCount;
                if (catCount != _hiddenCatalogCount || hidden.Count != _hiddenHiddenCount)
                {
                    if (!_clHidden.ContainsFocus) FillHiddenList();
                }
            }
            RefreshConnectionFields();
        }
        else if (_app.SettingsTab == 3)
        {
            RefreshGames();
        }
    }

    public void RefreshGames()
    {
        if (_lblGames == null) return;
        Pal p = P;
        GameList g = _app.Games;
        string text;
        Color col;
        if (_app.GamesLoading || !g.Ok)
        {
            if (!string.IsNullOrEmpty(g.Error) && !_app.GamesLoading) { text = Loc.T("Could not read the running app list from the sensor app. (") + g.Error + ")"; col = p.Danger; }
            else { text = Loc.T("Reading the running app list from the bridge…"); col = p.Muted; }
        }
        else
        {
            string rtss = g.Rtss ? Loc.T("running") : Loc.T("not running");
            string running = string.IsNullOrEmpty(g.Running) ? "" : " · " + Loc.T("RTSS fullscreen: ") + g.Running;
            text = g.Games.Count == 0
                ? Loc.T("RTSS: ") + rtss + running + " · " + Loc.T("No running apps found. Open the game or app, then press Refresh.")
                : Loc.T("RTSS: ") + rtss + running + " · " + g.Games.Count + " " + Loc.T("running apps: ") + string.Join(", ", g.Games.Take(40));
            col = g.Rtss ? p.Success : p.Muted;
        }
        if (text != _gamesTextShown)
        {
            _gamesTextShown = text;
            _lblGames.Text = text;
            _lblGames.ForeColor = col;
        }
    }

    public void OnGamesUpdated()
    {
        RefreshGames();
        if (_needGamesRebuild)
        {
            _needGamesRebuild = false;
            Rebuild();
        }
    }

    // ── Appearance ───────────────────────────────────────────────────────────

    private void AddDashboardSelector(ref int y)
    {
        Pal p = P;
        Sec s = NewSection("Dashboard to edit", "Appearance and card changes apply to the selected dashboard. Connection, clock, brightness, screensaver and kiosk settings are shared by all dashboards.", y);
        var names = new List<string> { Loc.T("Main dashboard") };
        foreach (Profile pr in _app.Layout.Profiles) names.Add("Profile: " + DashCanvas.CleanText(pr.Name));
        int sel = Pid.HasValue ? Pid.Value + 1 : 0;
        var combo = MkCombo(names.ToArray(), sel, i =>
        {
            _app.EditPid = i == 0 ? "" : _app.Layout.Profiles[i - 1].Id;
            _app.CardsPageId = "";
            Rebuild();
        }, 300);
        AddRow(s, "Dashboard", combo);
        FinishSection(s, ref y);
    }

    private void BuildAppearance(ref int y)
    {
        AddDashboardSelector(ref y);
        Pal p = P;
        int? pid = Pid;
        // Language
        {
            Sec s = NewSection("Language", "The app follows the device language by default. Choose a language to override it.", y);
            int li = Array.IndexOf(Model.UI_LANGUAGES, _app.Layout.UiLanguage); if (li < 0) li = 0;
            AddRow(s, "Language", MkCombo(Model.UI_LANGUAGE_LABELS, li, i =>
            {
                _app.Layout.UiLanguage = Model.UI_LANGUAGES[i];
                Loc.Apply(_app.Layout.UiLanguage);
                _app.MarkEdited();
                Rebuild();
            }, 280));
            FinishSection(s, ref y);
        }
        // Theme presets
        {
            Sec s = NewSection("Theme preset", "Ready-made color themes for the selected dashboard. Pick a preset from the list to apply its colors, card style and background. The preview shows the selected theme.", y);
            string curPreset = _app.Layout.GetThemePreset(pid);
            int presetIdx = Array.FindIndex(Model.PRESETS, pr => pr.Key == curPreset);
            var presetNames = new List<string>();
            if (presetIdx < 0) presetNames.Add("Custom colors");
            presetNames.AddRange(Model.PRESETS.Select(pr => PresetLabel(pr.Name)));
            int offset = presetIdx < 0 ? 1 : 0;
            Color[] CurrentSwatches()
            {
                string[] def = Model.PresetColors(Model.PRESETS[0]);
                var arr = new Color[Model.THEME_KEYS.Length];
                for (int k = 0; k < arr.Length; k++) arr[k] = Theme.ParseHex(_app.Layout.ThemeColor(pid, Model.THEME_KEYS[k], def[k]), Color.Black);
                return arr;
            }
            var themeCombo = new Dropdown(presetNames.ToArray(), presetIdx < 0 ? 0 : presetIdx + offset, p, 300) { Height = 34 };
            themeCombo.Font = F(13.5f);
            themeCombo.SwatchesFor = i =>
            {
                int pi = i - offset;
                if (pi < 0 || pi >= Model.PRESETS.Length) return CurrentSwatches();
                return Model.PresetColors(Model.PRESETS[pi]).Select(h => Theme.ParseHex(h, Color.Black)).ToArray();
            };
            themeCombo.SelectedIndexChanged += (_, _) =>
            {
                if (_loading) return;
                int pi = themeCombo.SelectedIndex - offset;
                if (pi < 0 || pi >= Model.PRESETS.Length) return;
                _app.Layout.ApplyPreset(pid, Model.PRESETS[pi].Key);
                _app.MarkEdited();
                Rebuild();
            };
            AddRow(s, "Theme", themeCombo);
            Preset selPreset = presetIdx >= 0 ? Model.PRESETS[presetIdx] : null;
            AddRow(s, "Preview", new ThemePreview(selPreset, _app.Layout, pid, p) { Height = 150, Width = Math.Max(200, s.Width - 250 - 6) });
            AddRow(s, "Current colors", new ThemeSwatches(_app.Layout, pid, p));
            AddPara(s, "A preset also sets the card style (Glass for glass presets) and the background style. Fine-tune them below, or pick custom colors in Colors.", p.Muted, 11.5f);
            FinishSection(s, ref y);
        }
        // UI style
        {
            Sec s = NewSection("UI Style", "Liquid Glass: clear glass cards with a bright rim. Material You: colors from your wallpaper and the system dark mode. HUD: dark glass panels with thin borders, colored uppercase titles and clean charts without axes.", y);
            string[] cs = { "Solid", "Glass", "Outline", "Liquid Glass", "Material You", "HUD" };
            string[] csKeys = { "solid", "glass", "outline", "liquid", "material", "hud" };
            int csi = Array.IndexOf(csKeys, _app.Layout.GetCardStyle(pid)); if (csi < 0) csi = 0;
            AddRow(s, "Card style", MkCombo(cs, csi, i => { _app.Layout.SetCardStyle(pid, csKeys[i]); _app.MarkEdited(); Rebuild(); }, 220));
            string[] bsKeys = { "solid", "gradient", "glow", "aurora", "tonal", "image" };
            string[] bsLabels = { "Solid", "Gradient", "Glow", "Aurora", "Tonal", "Wallpaper image" };
            int bsi = Array.IndexOf(bsKeys, _app.Layout.GetBgStyle(pid)); if (bsi < 0) bsi = 0;
            AddRow(s, "Background style", MkCombo(bsLabels, bsi, i => { _app.Layout.SetBgStyle(pid, bsKeys[i]); _app.MarkEdited(); Rebuild(); }, 220));
            AddRow(s, "Card transparency (%)", MkNum(_app.Layout.GetCardTransparency(pid), 0, 100, 5, v => { _app.Layout.SetCardTransparency(pid, (int)v); _app.MarkEdited(); }));
            AddFlow(s,
                MkBtn("Choose wallpaper image…", () => _app.RerasterizeWallpaperFromPicker(), "tonal"),
                MkBtn("Remove wallpaper", () =>
                {
                    try
                    {
                        string wp = ThemeExtra.WallpaperPath(_app.DataDir);
                        if (File.Exists(wp)) File.Delete(wp);
                    }
                    catch { }
                    _app.LoadWallpaper();
                    if (_app.Layout.GetBgStyle(pid) == "image") _app.Layout.SetBgStyle(pid, "solid");
                    _app.MarkEdited();
                    _app.Toast("Wallpaper removed");
                    Rebuild();
                }, "secondary"));
            AddPara(s, Loc.T("Font family: ") + GoogleFonts.Normalize(_app.Layout.GetFontFamily(pid)) + ". " + Loc.T("Settings text size: ") + _app.Layout.GetSettingsFontSize(pid) + "%.", p.Muted, 11.5f);
            FinishSection(s, ref y);
        }
        // Colors
        {
            Sec s = NewSection("Colors", "Click a color button to open the color picker. Colors apply to the selected dashboard only.", y);
            for (int i = 0; i < Model.THEME_KEYS.Length; i++)
            {
                string key = Model.THEME_KEYS[i];
                string cur = _app.Layout.ThemeColor(pid, key, Model.PresetColors(Model.PRESETS[0])[i]);
                string capturedKey = key;
                var btn = MkColorBtn(cur, hex =>
                {
                    _app.Layout.ThemeMut(pid)[capturedKey] = hex;
                    _app.MarkEdited();
                });
                AddRow(s, Model.THEME_LABELS[i], btn);
            }
            FinishSection(s, ref y);
        }
        // Typography
        {
            Sec s = NewSection("Typography", "Google Fonts are built in. Pick a font for dashboard cards and numbers; the preview shows the selected font. Text size scales card text from 50% to 200%.", y);
            string[] fams = GoogleFonts.Names;
            string curFam = GoogleFonts.Normalize(_app.Layout.GetFontFamily(pid));
            int famIdx = Array.IndexOf(fams, curFam); if (famIdx < 0) famIdx = 0;
            var cbFam = new Dropdown(fams, famIdx, p, 280) { Height = 34 };
            cbFam.Font = F(13.5f);
            cbFam.ItemFont = i => GoogleFonts.CreateFont(fams[i], 13.5f, false);
            cbFam.SelectedIndexChanged += (_, _) =>
            {
                if (_loading) return;
                _app.Layout.SetFontFamily(pid, fams[cbFam.SelectedIndex]);
                _app.MarkEdited();
                Rebuild();
            };
            AddRow(s, "Font", cbFam);
            AddRow(s, "Preview", new FontPreview(fams[cbFam.SelectedIndex], p) { Height = 96, Width = Math.Max(200, s.Width - 250 - 6) });
            AddRow(s, "Text size (%)", MkNum(_app.Layout.GetSettingsFontSize(pid), 50, 200, 5, v => { _app.Layout.SetSettingsFontSize(pid, (int)v); _app.MarkEdited(); }));
            AddPara(s, "Text size range: 50% to 200%. The same value is sent to the tablet.", p.Muted, 11.5f);
            FinishSection(s, ref y);
        }
        // Clock, weather & battery
        {
            Sec s = NewSection("Clock, weather & battery", "Clock and date format, clock, weather and battery styles, weather on the dashboard header, and a battery indicator. These header settings are shared by all dashboards.", y);
            _headerPreview = new HeaderStylePreview
            {
                Layout = _app.Layout, Palette = P, Sensors = _app.Sensors,
                Width = s.Width, Height = Math.Max(88, _app.Layout.TopBarHeight + 20), Margin = new Padding(0, 2, 0, 8),
            };
            s.Stack.Controls.Add(_headerPreview);
            int ti = Array.IndexOf(Model.TIME_FORMATS, _app.Layout.ClockTimeFormat); if (ti < 0) ti = 0;
            AddRow(s, "Time format", MkCombo(Model.TIME_FORMAT_LABELS, ti, i => { _app.Layout.ClockTimeFormat = Model.TIME_FORMATS[i]; _app.MarkEdited(); _headerPreview?.Invalidate(); }, 280));
            int di = Array.IndexOf(Model.DATE_FORMATS, _app.Layout.ClockDateFormat); if (di < 0) di = 0;
            AddRow(s, "Date format", MkCombo(Model.DATE_FORMAT_LABELS, di, i => { _app.Layout.ClockDateFormat = Model.DATE_FORMATS[i]; _app.MarkEdited(); _headerPreview?.Invalidate(); }, 280));
            int csi = Array.IndexOf(Model.CLOCK_STYLES, _app.Layout.ClockStyle); if (csi < 0) csi = 0;
            AddRow(s, "Clock style", MkCombo(Model.CLOCK_STYLE_LABELS, csi, i => { _app.Layout.ClockStyle = Model.CLOCK_STYLES[i]; _app.MarkEdited(); _headerPreview?.Invalidate(); }, 280));
            int wsi = Array.IndexOf(Model.WEATHER_STYLES, _app.Layout.WeatherStyle); if (wsi < 0) wsi = 0;
            AddRow(s, "Weather style", MkCombo(Model.WEATHER_STYLE_LABELS, wsi, i => { _app.Layout.WeatherStyle = Model.WEATHER_STYLES[i]; _app.MarkEdited(); _headerPreview?.Invalidate(); }, 280));
            int bsi = Array.IndexOf(Model.BATTERY_STYLES, _app.Layout.BatteryStyle); if (bsi < 0) bsi = 0;
            AddRow(s, "Battery style", MkCombo(Model.BATTERY_STYLE_LABELS, bsi, i => { _app.Layout.BatteryStyle = Model.BATTERY_STYLES[i]; _app.MarkEdited(); _headerPreview?.Invalidate(); }, 280));
            AddFlow(s,
                MkCheck("Weather in the header", _app.Layout.WeatherEnabled, v => { _app.Layout.WeatherEnabled = v; _app.MarkEdited(); _headerPreview?.Invalidate(); }),
                MkCheck("Battery indicator", _app.Layout.BatteryEnabled, v => { _app.Layout.BatteryEnabled = v; _app.MarkEdited(); _headerPreview?.Invalidate(); }));
            AddPara(s, "On the tablet, tap the weather in the top bar to open full details: feels like, humidity, wind, rain, pressure, hourly and daily forecast.", p.Muted, 11.5f);
            FinishSection(s, ref y);
        }
        // Top bar
        {
            Sec s = NewSection("Top bar", "Customize the dashboard top bar: background, brand, profile pill, clock, weather, battery and game pill. These settings are shared by all dashboards.", y);
            void RefreshPreview()
            {
                if (_headerPreview != null)
                {
                    _headerPreview.Height = Math.Max(88, _app.Layout.TopBarHeight + 20);
                    _headerPreview.Invalidate();
                }
            }
            void MoveItem(string token, int dir)
            {
                var list = _app.Layout.TopBarOrderList();
                int idx = list.IndexOf(token);
                int j = idx + dir;
                if (idx < 0 || j < 0 || j >= list.Count) return;
                (list[idx], list[j]) = (list[j], list[idx]);
                _app.Layout.TopBarOrder = string.Join(",", list);
                _app.MarkEdited();
                Rebuild();
            }
            AddRow(s, "Height", MkNum(_app.Layout.TopBarHeight, 48, 110, 2, v => { _app.Layout.TopBarHeight = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            AddRow(s, "Side padding", MkNum(_app.Layout.TopBarPadding, 8, 56, 2, v => { _app.Layout.TopBarPadding = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            AddFlow(s,
                MkCheck("Background", _app.Layout.TopBarBackground, v => { _app.Layout.TopBarBackground = v; _app.MarkEdited(); RefreshPreview(); }),
                MkCheck("Bottom border", _app.Layout.TopBarBorder, v => { _app.Layout.TopBarBorder = v; _app.MarkEdited(); RefreshPreview(); }));
            AddRow(s, "Background opacity (%)", MkNum(_app.Layout.TopBarBackgroundAlpha, 0, 100, 5, v => { _app.Layout.TopBarBackgroundAlpha = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            AddFlow(s,
                MkCheck("Show brand", _app.Layout.TopBarShowBrand, v => { _app.Layout.TopBarShowBrand = v; _app.MarkEdited(); RefreshPreview(); }),
                MkCheck("Two-color brand", _app.Layout.TopBarBrandAccent, v => { _app.Layout.TopBarBrandAccent = v; _app.MarkEdited(); RefreshPreview(); }));
            var tbBrand = MkText(_app.Layout.TopBarBrandText, 280, "Hardware Monitor");
            tbBrand.TextChanged += (_, _) => { if (_loading) return; _app.Layout.TopBarBrandText = tbBrand.Text; _app.MarkEdited(); RefreshPreview(); };
            AddRow(s, "Brand text", tbBrand);
            AddRow(s, "Brand size", MkNum(_app.Layout.TopBarBrandSize, 10, 40, 1, v => { _app.Layout.TopBarBrandSize = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            AddFlow(s, MkCheck("Show profile pill", _app.Layout.TopBarShowProfile, v => { _app.Layout.TopBarShowProfile = v; _app.MarkEdited(); RefreshPreview(); }));
            var tbPrefix = MkText(_app.Layout.TopBarProfilePrefix, 280, "Profile · ");
            tbPrefix.TextChanged += (_, _) => { if (_loading) return; _app.Layout.TopBarProfilePrefix = tbPrefix.Text; _app.MarkEdited(); RefreshPreview(); };
            AddRow(s, "Profile prefix", tbPrefix);
            AddFlow(s,
                MkCheck("Show clock", _app.Layout.TopBarShowClock, v => { _app.Layout.TopBarShowClock = v; _app.MarkEdited(); RefreshPreview(); }),
                MkCheck("Show game pill", _app.Layout.TopBarShowGame, v => { _app.Layout.TopBarShowGame = v; _app.MarkEdited(); RefreshPreview(); }));
            AddRow(s, "Clock scale (%)", MkNum(_app.Layout.TopBarClockScale, 70, 160, 5, v => { _app.Layout.TopBarClockScale = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            AddRow(s, "Weather scale (%)", MkNum(_app.Layout.TopBarWeatherScale, 70, 160, 5, v => { _app.Layout.TopBarWeatherScale = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            AddRow(s, "Battery scale (%)", MkNum(_app.Layout.TopBarBatteryScale, 70, 160, 5, v => { _app.Layout.TopBarBatteryScale = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            AddRow(s, "Item gap", MkNum(_app.Layout.TopBarGap, 4, 40, 1, v => { _app.Layout.TopBarGap = (int)v; _app.MarkEdited(); RefreshPreview(); }));
            int gsi = Array.IndexOf(Model.GAME_STYLES, _app.Layout.TopBarGameStyle); if (gsi < 0) gsi = 0;
            AddRow(s, "Game pill style", MkCombo(Model.GAME_STYLE_LABELS, gsi, i => { _app.Layout.TopBarGameStyle = Model.GAME_STYLES[i]; _app.MarkEdited(); RefreshPreview(); }, 280));
            AddPara(s, "Order of the right side items, from left to right. Use the arrows to move an item.", p.Muted, 11.5f);
            var orderList = _app.Layout.TopBarOrderList();
            for (int oi = 0; oi < orderList.Count; oi++)
            {
                string token = orderList[oi];
                var rowFlow = new FlowLayoutPanel
                {
                    FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = false, Width = 260, Height = 34,
                    BackColor = p.Card, Margin = new Padding(0), Padding = new Padding(0),
                };
                var lblItem = MkLabel(Loc.T(Model.TopBarItemLabel(token)), p.Text, 12.5f, true);
                lblItem.AutoSize = false;
                lblItem.Width = 150;
                lblItem.Height = 32;
                lblItem.TextAlign = ContentAlignment.MiddleLeft;
                lblItem.Margin = new Padding(0, 0, 8, 0);
                var bLeft = MkBtn("◀", () => MoveItem(token, -1), "secondary", 40);
                bLeft.Enabled = oi > 0;
                bLeft.Margin = new Padding(0, 0, 6, 0);
                var bRight = MkBtn("▶", () => MoveItem(token, 1), "secondary", 40);
                bRight.Enabled = oi < orderList.Count - 1;
                bRight.Margin = new Padding(0, 0, 0, 0);
                rowFlow.Controls.Add(lblItem);
                rowFlow.Controls.Add(bLeft);
                rowFlow.Controls.Add(bRight);
                AddRow(s, Loc.T("Position ") + (oi + 1), rowFlow);
            }
            FinishSection(s, ref y);
        }
    }

    // ── Cards ────────────────────────────────────────────────────────────────

    private void BuildCards(ref int y)
    {
        AddDashboardSelector(ref y);
        Pal p = P;
        int? pid = Pid;
        var pages = _app.Layout.PagesOf(pid);
        if (string.IsNullOrEmpty(_app.CardsPageId) || _app.Layout.FindPage(pid, _app.CardsPageId) == null)
            _app.CardsPageId = _app.Layout.GetDefaultPageId(pid);
        if (pages.Count > 0 && _app.Layout.FindPage(pid, _app.CardsPageId) == null) _app.CardsPageId = pages[0].Id;
        string pageId = _app.CardsPageId;
        string defaultPage = _app.Layout.GetDefaultPageId(pid);

        // Pages
        {
            Sec s = NewSection("Pages", "Pages group cards into screens. Page chips are shown on the dashboard when there is more than one page.", y);
            var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = p.Card, Margin = new Padding(0, 2, 0, 4) };
            foreach (PageDef pg in pages)
            {
                string label = (pg.Id == defaultPage ? "★ " : "") + Loc.T(pg.Name);
                PageDef captured = pg;
                fl.Controls.Add(MkBtn(label, () => { _app.CardsPageId = captured.Id; Rebuild(); }, pg.Id == pageId ? "tonal" : "secondary"));
            }
            s.Stack.Controls.Add(fl);
            AddFlow(s, MkBtn("+ Add page", () =>
            {
                string id = Model.NewId("page_");
                _app.Layout.PagesOf(pid).Add(new PageDef { Id = id, Name = Loc.T("Page ") + (_app.Layout.PagesOf(pid).Count + 1) });
                _app.CardsPageId = id;
                _app.MarkEdited();
                Rebuild();
            }, "tonal"));
            FinishSection(s, ref y);
        }
        // Selected page
        PageDef active = _app.Layout.FindPage(pid, pageId);
        if (active != null)
        {
            PageDef activeCopy = active;
            bool isDefault = active.Id == defaultPage;
            Sec s = NewSection(Loc.T("Selected page: ") + Loc.T(active.Name), null, y);
            var tbName = MkText(Loc.T(active.Name), 280, "Page name");
            tbName.TextChanged += (_, _) =>
            {
                if (_loading) return;
                string v = tbName.Text.Trim();
                if (v.Length > 0) { activeCopy.Name = v; _app.MarkEdited(); }
            };
            AddRow(s, "Page name", tbName);
            var btns = new List<Control>();
            if (isDefault) btns.Add(MkBtn("★ Default page", () => { }, "tonal"));
            else btns.Add(MkBtn("Set as default", () => { _app.Layout.SetDefaultPageId(pid, activeCopy.Id); _app.MarkEdited(); Rebuild(); }, "secondary"));
            if (pages.Count > 1)
            {
                btns.Add(MkBtn("Delete page", () =>
                {
                    var res = MessageBox.Show(this, string.Format(Loc.T("Delete \"{0}\"?\n\nCards on this page will move to the default page."), activeCopy.Name), Loc.T("Delete page"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                    if (res != DialogResult.OK) return;
                    string def = _app.Layout.GetDefaultPageId(pid);
                    if (def == activeCopy.Id) def = pages.FirstOrDefault(pg => pg.Id != activeCopy.Id)?.Id ?? "";
                    foreach (CardSpec c in _app.Layout.CardsOf(pid)) if (c.PageId == activeCopy.Id) c.PageId = def;
                    _app.Layout.PagesOf(pid).RemoveAll(pg => pg.Id == activeCopy.Id);
                    if (def.Length > 0) _app.Layout.SetDefaultPageId(pid, def);
                    _app.CardsPageId = def;
                    _app.MarkEdited();
                    Rebuild();
                }, "danger"));
            }
            AddFlow(s, btns.ToArray());
            AddDivider(s);
            AddRow(s, "Auto-rotate pages every (seconds, 0 = off)", MkNum(_app.Layout.GetPageRotateSec(pid), 0, 3600, 5, v =>
            {
                int val = v == 0 ? 0 : Math.Max((int)v, 5);
                _app.Layout.SetPageRotateSec(pid, val);
                _app.MarkEdited();
            }));
            AddPara(s, "Auto-rotation moves to the next page after the given number of seconds. Values below 5 seconds are raised to 5.", p.Muted, 11f);
            FinishSection(s, ref y);
        }
        // Add cards
        {
            Sec s = NewSection("Add cards", "New cards are added to the selected page. Open the card editor to choose sensors, charts, layout and colors.", y);
            string currentPage = pageId;
            AddFlow(s, MkBtn("+ Add Card", () =>
            {
                if (_app.Layout.PagesOf(pid).Count == 0)
                {
                    string pgid = Model.NewId("page_");
                    _app.Layout.PagesOf(pid).Add(new PageDef { Id = pgid, Name = Loc.T("Main") });
                    _app.Layout.SetDefaultPageId(pid, pgid);
                    currentPage = pgid;
                    _app.CardsPageId = pgid;
                }
                CardSpec card = CardSpec.NewAdded(currentPage);
                _app.Layout.CardsOf(pid).Add(card);
                _app.MarkEdited();
                _app.OpenCardEditor(card.Id, true);
            }, "primary"));
            FinishSection(s, ref y);
        }
        // Cards list
        {
            Sec s = NewSection("Cards on this page", "Use the arrows to change the order in which cards fill the 12-column grid. Edit opens the full card editor.", y);
            List<int> idxs = _app.Layout.CardsForPage(pid, pageId);
            if (idxs.Count == 0) AddPara(s, "No cards on this page yet. Add a card above, or select another page.", p.Muted, 12f);
            for (int pos = 0; pos < idxs.Count; pos++)
            {
                int ci = idxs[pos];
                CardSpec card = _app.Layout.CardsOf(pid)[ci];
                string rowTitle = $"{ci + 1}. {(string.IsNullOrEmpty(card.Title) ? Loc.T("Card") : DashCanvas.CleanText(card.Title))}";
                string rowDims = $"{card.ColSpan}/12 × {card.RowSpan / 2.0:0.#} {Loc.T("rows")}  ·  {card.Charts.Count} {Loc.T("charts")}  ·  {card.Sensors.Count} {Loc.T("sensors")}";
                var row = new Panel { Width = s.Width, Height = 48, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
                var l1 = new Label { Text = rowTitle, AutoSize = false, Width = s.Width - 314, Height = 22, Location = new Point(0, 3), ForeColor = p.Text, BackColor = p.Card, Font = F(12.5f, true), AutoEllipsis = true };
                var l2 = new Label { Text = rowDims, AutoSize = false, Width = s.Width - 314, Height = 20, Location = new Point(0, 24), ForeColor = p.Muted, BackColor = p.Card, Font = F(11.5f) };
                row.Controls.Add(l1); row.Controls.Add(l2);
                int rx = s.Width - 306;
                string cardId = card.Id;
                int capturedPos = pos;
                var bEdit = MkBtn("Edit", () => _app.OpenCardEditor(cardId, true), "primary", 86); bEdit.Location = new Point(rx, 6); rx += 90;
                var bUp = MkBtn("▲", () => { _app.ReorderCard(pid, pageId, capturedPos, capturedPos - 1); _app.StructureChanged(); }, "secondary", 34); bUp.Location = new Point(rx, 6); bUp.Enabled = pos > 0; rx += 38;
                var bDown = MkBtn("▼", () => { _app.ReorderCard(pid, pageId, capturedPos, capturedPos + 1); _app.StructureChanged(); }, "secondary", 34); bDown.Location = new Point(rx, 6); bDown.Enabled = pos + 1 < idxs.Count; rx += 38;
                var bDel = MkBtn("✕", () =>
                {
                    var res = MessageBox.Show(this, string.Format(Loc.T("Remove \"{0}\" from this dashboard?"), string.IsNullOrEmpty(card.Title) ? Loc.T("Card") : card.Title), Loc.T("Delete card"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                    if (res != DialogResult.OK) return;
                    _app.Layout.CardsOf(pid).RemoveAll(c => c.Id == cardId);
                    _app.StructureChanged();
                }, "danger", 34); bDel.Location = new Point(rx, 6);
                row.Controls.Add(bEdit); row.Controls.Add(bUp); row.Controls.Add(bDown); row.Controls.Add(bDel);
                s.Stack.Controls.Add(row);
            }
            FinishSection(s, ref y);
        }
    }

    // ── Game profiles ────────────────────────────────────────────────────────

    private void BuildProfiles(ref int y)
    {
        Pal p = P;
        {
            Sec s = NewSection("Running apps", "Pick a running app for a game profile. RTSS is used only to check when the profile's process is running full screen.", y);
            _lblGames = MkLabel("", p.Muted, 11.5f, false, s.Width - 8);
            s.Stack.Controls.Add(_lblGames);
            AddFlow(s, MkBtn("Refresh running apps", () => { _needGamesRebuild = true; _app.RequestGames(); RefreshGames(); }, "tonal"));
            FinishSection(s, ref y);
            if (!_app.GamesLoading && (Environment.TickCount64 / 1000 - _app.GamesFetchedAt > 60 || !_app.Games.Ok))
            {
                _app.RequestGames();
            }
        }
        {
            Sec s = NewSection("Game profiles", "Each profile has its own cards, pages and look. Shared settings (connection, clock, brightness, screensaver, kiosk) are common to all dashboards.", y);
            Profile sel = null;
            if (Pid.HasValue) sel = _app.Layout.Profiles[Pid.Value];
            if (_app.Layout.Profiles.Count == 0)
            {
                AddPara(s, "No game profiles yet. Add one below to give a game its own dashboard.", p.Muted, 12f);
            }
            else
            {
                foreach (Profile pr in _app.Layout.Profiles)
                {
                    string pidStr = pr.Id;
                    string match = string.IsNullOrEmpty(pr.Match) ? Loc.T("no executable") : pr.Match;
                    var row = new Panel { Width = s.Width, Height = 42, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
                    bool active = sel != null && sel.Id == pr.Id;
                    var l = new Label
                    {
                        Text = $"{DashCanvas.CleanText(pr.Name)}  ·  {pr.Cards.Count} {Loc.T("cards")}  ·  {Loc.T("exe: ")}{match}",
                        AutoSize = false, Width = s.Width - 250, Height = 34, Location = new Point(0, 3), TextAlign = ContentAlignment.MiddleLeft,
                        ForeColor = active ? p.Accent : p.Text, BackColor = p.Card, Font = F(12.5f, active), AutoEllipsis = true,
                    };
                    var bSel = MkBtn(active ? "Selected" : "Select", () => { _app.EditPid = pidStr; _app.CardsPageId = ""; if (_app.PreviewPid != "auto") _app.PreviewPid = pidStr; Rebuild(); }, active ? "tonal" : "secondary", 86);
                    bSel.Location = new Point(s.Width - 236, 4);
                    var bCards = MkBtn("Edit cards", () => { _app.EditPid = pidStr; _app.CardsPageId = ""; _app.ShowSettings(2); }, "secondary", 130);
                    bCards.Location = new Point(s.Width - 146, 4);
                    row.Controls.Add(l); row.Controls.Add(bSel); row.Controls.Add(bCards);
                    s.Stack.Controls.Add(row);
                }
            }
            FinishSection(s, ref y);
        }
        if (Pid.HasValue)
        {
            Profile pr = _app.Layout.Profiles[Pid.Value];
            string profileId = pr.Id;
            Sec s = NewSection(Loc.T("Selected profile: ") + DashCanvas.CleanText(pr.Name), null, y);
            var tbName = MkText(pr.Name, 280, "Profile name");
            tbName.TextChanged += (_, _) =>
            {
                if (_loading) return;
                string v = tbName.Text.Trim();
                if (v.Length > 0) { pr.Name = v; _app.MarkEdited(); }
            };
            AddRow(s, "Name", tbName);
            var tbMatch = MkText(pr.Match, 280, "game.exe, game name");
            tbMatch.TextChanged += (_, _) =>
            {
                if (_loading) return;
                pr.Match = tbMatch.Text.Trim();
                _app.MarkEdited();
            };
            AddRow(s, "Match (game name or process)", tbMatch);
            var appItems = new List<string> { Loc.T("— Choose a running app —") };
            foreach (string gm in _app.Games.Games) if (!appItems.Contains(gm, StringComparer.OrdinalIgnoreCase)) appItems.Add(gm);
            if (!string.IsNullOrEmpty(pr.Match) && !appItems.Contains(pr.Match, StringComparer.OrdinalIgnoreCase)) appItems.Add(pr.Match);
            int appSel = 0;
            for (int i = 1; i < appItems.Count; i++) if (string.Equals(appItems[i], pr.Match, StringComparison.OrdinalIgnoreCase)) { appSel = i; break; }
            var cbApp = MkCombo(appItems.ToArray(), appSel, i =>
            {
                if (i <= 0) return;
                pr.Match = appItems[i];
                tbMatch.Text = pr.Match;
                _app.MarkEdited();
            }, 300);
            AddRow(s, "Running app", cbApp);
            AddFlow(s,
                MkBtn("Browse executable…", () =>
                {
                    using var dlg = new OpenFileDialog { Title = Loc.T("Choose game executable"), Filter = Loc.T("Programs (*.exe)|*.exe|All files|*.*") };
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                    pr.Match = Path.GetFileName(dlg.FileName);
                    tbMatch.Text = pr.Match;
                    _app.MarkEdited();
                    Rebuild();
                }, "secondary"),
                MkBtn("Refresh running apps", () => { _needGamesRebuild = true; _app.RequestGames(); RefreshGames(); }, "tonal"));
            AddPara(s, "The profile opens automatically when the running fullscreen process matches this executable or name (comma separated values are allowed). RTSS reports the fullscreen app.", p.Muted, 11f);
            AddFlow(s,
                MkBtn("Copy main look", () => { _app.Layout.CopyLookTo(pr); _app.MarkEdited(); Rebuild(); }, "tonal"),
                MkBtn("Edit cards", () => { _app.CardsPageId = ""; _app.ShowSettings(2); }, "secondary"),
                MkBtn("Delete profile", () =>
                {
                    var res = MessageBox.Show(this, string.Format(Loc.T("Delete profile \"{0}\" and its cards?"), pr.Name), Loc.T("Delete profile"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
                    if (res != DialogResult.OK) return;
                    _app.Layout.Profiles.RemoveAll(x => x.Id == profileId);
                    _app.EditPid = "";
                    if (_app.PreviewPid == profileId) _app.PreviewPid = "auto";
                    _app.MarkEdited();
                    _app.UpdateTopBar(true);
                    Rebuild();
                }, "danger"));
            FinishSection(s, ref y);
        }
        {
            Sec s = NewSection("Add game profile", "Creates a new dashboard with one page named Main and the same look as the main dashboard. Choose its game in the profile list.", y);
            AddFlow(s, MkBtn("+ Add game profile", () =>
            {
                Profile pnew = Profile.NewAdded(_app.Layout.Profiles.Count + 1);
                _app.Layout.CopyLookTo(pnew);
                if (pnew.Pages.Count == 0)
                {
                    string pgid = Model.NewId("page_");
                    pnew.Pages.Add(new PageDef { Id = pgid, Name = Loc.T("Main") });
                    pnew.DefaultPageId = pgid;
                }
                _app.Layout.Profiles.Add(pnew);
                _app.EditPid = pnew.Id;
                _app.CardsPageId = "";
                _app.MarkEdited();
                Rebuild();
            }, "primary"));
            FinishSection(s, ref y);
        }
        RefreshGames();
    }

    // ── Import / Export ──────────────────────────────────────────────────────

    private void BuildImportExport(ref int y)
    {
        Pal p = P;
        {
            Sec s = NewSection("Backup (Export)", "Export saves the complete layout as one JSON file: the main dashboard, pages, all game profiles, look settings and shared settings. Keep this file as a backup or copy it to another PC.", y);
            AddFlow(s, MkBtn("Export JSON file…", () =>
            {
                using var dlg = new SaveFileDialog { Title = Loc.T("Export dashboard layout"), Filter = Loc.T("JSON files|*.json|All files|*.*"), FileName = "hardware-monitor-layout.json" };
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    File.WriteAllText(dlg.FileName, _app.Layout.ToJsonString(true));
                    _app.Toast(Loc.T("Layout exported"));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(FindForm(), Loc.T("Export failed: ") + ex.Message, "Hardware Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }, "tonal"));
            FinishSection(s, ref y);
        }
        {
            Sec s = NewSection("Restore (Import)", "Import reads a JSON file made by Export. The file replaces the whole dashboard layout on this PC and is sent to the tablet through the bridge.", y);
            AddFlow(s, MkBtn("Import JSON file…", () =>
            {
                using var dlg = new OpenFileDialog { Title = Loc.T("Import dashboard layout"), Filter = Loc.T("JSON files|*.json|All files|*.*") };
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                string text;
                try { text = File.ReadAllText(dlg.FileName); } catch (Exception ex) { MessageBox.Show(FindForm(), Loc.T("Import failed: ") + ex.Message, "Hardware Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                LayoutModel imported;
                try { imported = LayoutModel.FromJsonText(text); }
                catch (Exception ex) { MessageBox.Show(FindForm(), Loc.T("Import failed: ") + ex.Message, "Hardware Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (MessageBox.Show(FindForm(), Loc.T("Import this layout?\n\nIt replaces the whole dashboard layout on this PC."), Loc.T("Import dashboard layout"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                _app.Layout = imported;
                _app.Layout.Clamp();
                _app.EditPid = "";
                _app.CardsPageId = "";
                _app.PreviewPid = "auto";
                _app.MarkEdited();
                _app.RefreshUi(true, true);
                _app.Toast(Loc.T("Layout imported"));
            }, "primary"));
            FinishSection(s, ref y);
        }
        {
            Sec s = NewSection("Reset to defaults", "Reset removes custom pages, profiles, theme and settings and restores the default layout. Export a backup first if you want to keep your current layout.", y);
            AddFlow(s, MkBtn("Reset to defaults", () =>
            {
                if (MessageBox.Show(FindForm(), Loc.T("Reset the dashboard layout to defaults?\n\nCustom pages, profiles, theme and settings will be removed."), Loc.T("Reset to defaults"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
                string bridgeIp = _app.Layout.BridgeIp;
                _app.Layout = Model.Defaults();
                _app.Layout.BridgeIp = bridgeIp;
                _app.EditPid = "";
                _app.CardsPageId = "";
                _app.PreviewPid = "auto";
                _app.MarkEdited();
                _app.RefreshUi(true, true);
                _app.Toast(Loc.T("Layout reset to defaults"));
            }, "danger"));
            FinishSection(s, ref y);
        }
        {
            Sec s = NewSection("About layouts", "The desktop app edits the dashboard layout of the Android tablet app. Edits are sent to the bridge as a full layout. When the tablet is connected, it applies the layout and acknowledges it; the status shows Synced after that. If the tablet is offline, the edit stays pending until the tablet reconnects.", y);
            FinishSection(s, ref y);
        }
    }
}
