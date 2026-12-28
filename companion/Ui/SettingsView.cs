// Settings view: Connection, Appearance, Cards, Game Profiles, Import / Export.

using System.Globalization;
using System.Runtime.InteropServices;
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
    private bool _inPlaceUpdate;
    private bool _resizePending;
    private int _lastBuildWidth = -1;
    private int _lastTab = -1;

    // Connection tab references
    private Label _lblBridge1, _lblBridge2, _lblBridge3, _lblDevice, _lblTabletLock;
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
    private Label _lblAutoStart, _lblAccessKey;
    private Toggle _chkAutoStart;
    private InputBox _tbAccessKey;
    private TextBox _tbDiagnostics;
    private Label _lblUpdate;
    private UiButton _btnOpenUpdate;
    private HeaderStylePreview _headerPreview;
    private Pal _palBuilt;
    private ThemePreview _themePreview;
    private ThemeSwatches _themeSwatches;
    private Dropdown _cardStyleCombo, _bgStyleCombo;
    private Dropdown _themeCombo, _fontCombo;
    private int _themeOffset;
    private NumberBox _numTransparency, _numTextSize;
    private readonly List<(string key, ColorChip chip)> _colorChips = new();
    private FontPreview _fontPreview;
    private Label _lblFontInfo;

    // Cards tab references
    private readonly List<(string id, UiButton btn)> _pageChips = new();
    private InputBox _tbPageName;
    private Label _lblPageTitle;
    private UiButton _btnPageDefault, _btnPageSetDefault, _btnPageDelete;
    private FlowLayoutPanel _pageActionFlow;
    private Sec _cardsListSec;
    private int _cardsListY;
    private bool _cardsListBuilt;
    private Control _cardsSelectorPanel;
    private int _cardsBodyY;
    private bool _cardsBodyBuilt;

    // Profiles tab references
    private Label _lblGames;
    private int _gamesCountShown = -1;
    private string _gamesTextShown = "";
    private bool _needGamesRebuild;
    private readonly List<(string id, Label label, UiButton select)> _profileRows = new();
    private readonly List<Control> _profilesTailPanels = new();
    private int _profilesTailY;
    private bool _profilesTailBuilt;
    private Label _lblSelectedProfileTitle;

    private static readonly string[] TABS = { "Connection", "Appearance", "Cards", "Game Profiles", "Import / Export" };
    private static readonly string[] CARD_STYLE_KEYS = { "solid", "glass", "outline", "liquid", "material", "hud" };
    private static readonly string[] BG_STYLE_KEYS = { "solid", "gradient", "glow", "aurora", "tonal", "image" };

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
            if (_inRebuild || _inPlaceUpdate || _resizePending || !IsHandleCreated || !Visible || _content.Width <= 100) return;
            if (Math.Abs(TargetWidth() - _lastBuildWidth) <= 8) return;
            _resizePending = true;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _resizePending = false;
                    if (_inRebuild || _inPlaceUpdate || !IsHandleCreated || !Visible || _content.Width <= 100) return;
                    if (Math.Abs(TargetWidth() - _lastBuildWidth) > 8) Rebuild();
                }));
            }
            catch { _resizePending = false; }
        };
    }

    private Pal P => Theme.BuildPalette(_app.Layout, _app.ProfileIndexOpt(), _app.MaterialDark);
    private int? Pid => _app.ProfileIndexOpt();

    private int TargetWidth() => Math.Clamp(_content.ClientSize.Width - 36, 560, 920);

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

    private LinkLabel MkLink(string text, Action click)
    {
        Pal p = P;
        var l = new LinkLabel
        {
            Text = Loc.T(text), AutoSize = true, LinkColor = p.Accent, ActiveLinkColor = p.Accent,
            VisitedLinkColor = p.Accent, BackColor = p.Card, Font = F(12.5f, true),
            LinkBehavior = LinkBehavior.HoverUnderline, Cursor = Cursors.Hand,
            Margin = new Padding(6, 9, 6, 3),
        };
        l.LinkClicked += (_, _) => { try { click(); } catch { } };
        return l;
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
        public Label Title;
        public int Width;
        public Pal P;
    }

    private sealed class TopBarOrderRow
    {
        public string Token = "";
        public Label Pos, Name;
        public UiButton Left, Right;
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
        s.Title = lblT;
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
        _content.AutoScrollMinSize = new Size(0, y + 8);
    }

    private void AddRow(Sec s, string label, Control c, int labelW = 250)
    {
        Pal p = s.P;
        var row = new Panel { Width = s.Width, Height = Math.Max(36, c.Height + 6), Margin = new Padding(0, 2, 0, 2), BackColor = p.Card };
        string labelText = Loc.T(label);
        Font lf = F(12.5f);
        int need = TextRenderer.MeasureText(labelText, lf).Width + 16;
        int lw = Math.Min(Math.Max(labelW, need), Math.Max(labelW, s.Width - 136));
        var l = new Label
        {
            Text = labelText, AutoSize = false, Width = lw, Height = 34, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
            ForeColor = p.Text, BackColor = p.Card, Font = lf, Location = new Point(0, (row.Height - 34) / 2),
        };
        c.Location = new Point(lw, Math.Max(0, (row.Height - c.Height) / 2));
        c.Width = Math.Min(c.Width, Math.Max(120, s.Width - lw - 6));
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

    private void AddBullet(Sec s, string text, Color color, float px = 12.5f)
    {
        var l = MkLabel("• " + Loc.T(text), color, px, false, s.Width - 8);
        l.Margin = new Padding(4, 1, 0, 1);
        s.Stack.Controls.Add(l);
    }

    private void AddDivider(Sec s)
    {
        var d = new Panel { Height = 1, Width = s.Width, BackColor = Mix(s.P.Card, s.P.Text, 0.10f), Margin = new Padding(0, 6, 0, 6) };
        s.Stack.Controls.Add(d);
    }

    // ── Build ────────────────────────────────────────────────────────────────

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    private const int WM_SETREDRAW = 0x000B;

    public void Rebuild()
    {
        if (_inRebuild) return;
        _inRebuild = true;
        bool redraw = _content.IsHandleCreated && _content.Visible;
        try
        {
            _loading = true;
            if (redraw) SendMessage(_content.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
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
            _headerPreview = null;
            _themePreview = null;
            _themeSwatches = null;
            _cardStyleCombo = null;
            _bgStyleCombo = null;
            _themeCombo = null;
            _themeOffset = 0;
            _numTransparency = _numTextSize = null;
            _colorChips.Clear();
            _fontCombo = null;
            _fontPreview = null;
            _lblFontInfo = null;
            _pageChips.Clear();
            _tbPageName = null;
            _lblPageTitle = null;
            _btnPageDefault = _btnPageSetDefault = _btnPageDelete = null;
            _pageActionFlow = null;
            _cardsListSec = null;
            _cardsListY = 0;
            _cardsListBuilt = false;
            _cardsSelectorPanel = null;
            _cardsBodyY = 0;
            _cardsBodyBuilt = false;
            _profileRows.Clear();
            _profilesTailPanels.Clear();
            _profilesTailY = 0;
            _profilesTailBuilt = false;
            _lblSelectedProfileTitle = null;
            _lblBridge1 = _lblBridge2 = _lblBridge3 = _lblDevice = _lblTabletLock = null;
            _lblAutoStart = _lblAccessKey = null;
            _chkAutoStart = null;
            _tbAccessKey = null;
            _tbDiagnostics = null;
            _tbIp = null;
            _lblFind = _lblTest = null;
            _tbHiddenSearch = null;
            _lblHiddenCount = null;
            _clHidden = null;
            _lblMacErr = null;
            _lblGames = null;
            Pal p = P;
            _palBuilt = p;
            BackColor = p.Bg;
            _content.BackColor = p.Bg;
            _tabPanel.BackColor = p.Bg;
            _headerPanel.BackColor = p.Bg;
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
            _content.PerformLayout();
            if (keepScroll > 0) _content.AutoScrollPosition = new Point(0, keepScroll);
            _tabPanel.Invalidate();
            _headerPanel.Invalidate();
        }
        finally
        {
            if (redraw && _content.IsHandleCreated)
            {
                SendMessage(_content.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                _content.Invalidate(true);
                _content.Update();
            }
            _loading = false;
            _inRebuild = false;
        }
    }

    private void ApplyPaletteInPlace()
    {
        Pal oldP = _palBuilt;
        Pal newP = P;
        if (oldP == null || _inRebuild) return;
        _palBuilt = newP;
        BackColor = newP.Bg;
        _content.BackColor = newP.Bg;
        _tabPanel.BackColor = newP.Bg;
        _headerPanel.BackColor = newP.Bg;
        RethemeControl(_content, oldP, newP);
        _tabPanel.Invalidate();
        _headerPanel.Invalidate();
    }

    private static Color MapPalColor(Color c, Pal op, Pal np)
    {
        if (c.A == 0) return c;
        int a = c.ToArgb();
        if (a == op.Bg.ToArgb()) return np.Bg;
        if (a == op.Card.ToArgb()) return np.Card;
        if (a == op.CardSub.ToArgb()) return np.CardSub;
        if (a == op.Text.ToArgb()) return np.Text;
        if (a == op.Muted.ToArgb()) return np.Muted;
        if (a == op.Accent.ToArgb()) return np.Accent;
        if (a == op.Danger.ToArgb()) return np.Danger;
        if (a == op.Warning.ToArgb()) return np.Warning;
        if (a == op.Success.ToArgb()) return np.Success;
        if (a == op.Border.ToArgb()) return np.Border;
        if (a == Theme.Mix(op.Card, op.Text, 0.10f).ToArgb()) return Theme.Mix(np.Card, np.Text, 0.10f);
        return c;
    }

    private static void RethemeControl(Control c, Pal oldP, Pal newP)
    {
        if (c == null || c.IsDisposed) return;
        switch (c)
        {
            case InputBox ib: ib.SetPal(newP, newP.Card); return;
            case NumberBox nb: nb.SetPal(newP, newP.Card); return;
            case Dropdown dd: dd.SetPal(newP); return;
            case Toggle tg: tg.SetPal(newP); return;
            case UiButton ub: ub.SetPal(newP); return;
            case ColorChip cc: cc.SetPal(newP); return;
            case CheckList cl: cl.SetPal(newP); return;
            case HeaderStylePreview hp: hp.Palette = newP; hp.Invalidate(); return;
            case ThemePreview tp: tp.SetPal(newP); return;
            case ThemeSwatches ts: ts.SetPal(newP); return;
            case FontPreview fp: fp.SetPal(newP); return;
        }
        Color bg = c.BackColor;
        if (bg.A > 0)
        {
            Color nbg = MapPalColor(bg, oldP, newP);
            if (nbg.ToArgb() != bg.ToArgb()) c.BackColor = nbg;
        }
        Color fg = c.ForeColor;
        Color nfg = MapPalColor(fg, oldP, newP);
        if (nfg.ToArgb() != fg.ToArgb()) c.ForeColor = nfg;
        c.Invalidate();
        foreach (Control child in c.Controls) RethemeControl(child, oldP, newP);
    }

    private void SetComboIndex(Dropdown cb, int index)
    {
        if (cb == null || cb.IsDisposed || index < 0) return;
        bool was = _loading;
        _loading = true;
        try { cb.SelectedIndex = index; } finally { _loading = was; }
    }

    private void RefreshThemePreview(int? pid)
    {
        string curPreset = _app.Layout.GetThemePreset(pid);
        int idx = Array.FindIndex(Model.PRESETS, pr => pr.Key == curPreset);
        Preset preset = idx >= 0 ? Model.PRESETS[idx] : null;
        _themePreview?.Update(preset, _app.Layout, pid);
        _themeSwatches?.Invalidate();
    }

    private List<string> ThemePresetNames(int? pid, out int presetIdx, out int offset)
    {
        string curPreset = _app.Layout.GetThemePreset(pid);
        presetIdx = Array.FindIndex(Model.PRESETS, pr => pr.Key == curPreset);
        var names = new List<string>();
        if (presetIdx < 0) names.Add(Loc.T("Custom colors"));
        names.AddRange(Model.PRESETS.Select(pr => PresetLabel(pr.Name)));
        offset = presetIdx < 0 ? 1 : 0;
        return names;
    }

    private void RefreshThemeComboItems(int? pid)
    {
        if (_themeCombo == null || _themeCombo.IsDisposed) return;
        var names = ThemePresetNames(pid, out int presetIdx, out int offset);
        _themeOffset = offset;
        bool was = _loading;
        _loading = true;
        try { _themeCombo.SetItems(names.ToArray(), presetIdx < 0 ? 0 : presetIdx + offset); }
        finally { _loading = was; }
    }

    private void RefreshColorChips(int? pid)
    {
        if (_colorChips.Count == 0) return;
        string[] defaults = Model.PresetColors(Model.PRESETS[0]);
        foreach (var (key, chip) in _colorChips)
        {
            if (chip == null || chip.IsDisposed) continue;
            int idx = Array.IndexOf(Model.THEME_KEYS, key);
            if (idx < 0) continue;
            chip.SetHex(_app.Layout.ThemeColor(pid, key, defaults[idx]));
        }
    }

    private void RefreshAppearanceForDashboard()
    {
        if (_themeCombo == null || _themePreview == null || _fontCombo == null || _lblFontInfo == null)
        {
            Rebuild();
            return;
        }
        int? pid = Pid;
        RefreshThemeComboItems(pid);
        RefreshThemePreview(pid);
        _themeSwatches?.SetPid(pid);
        RefreshColorChips(pid);
        SetComboIndex(_cardStyleCombo, Array.IndexOf(CARD_STYLE_KEYS, _app.Layout.GetCardStyle(pid)));
        SetComboIndex(_bgStyleCombo, Array.IndexOf(BG_STYLE_KEYS, _app.Layout.GetBgStyle(pid)));
        if (_numTransparency != null) _numTransparency.Value = _app.Layout.GetCardTransparency(pid);
        string[] fams = GoogleFonts.Names;
        string curFam = GoogleFonts.Normalize(_app.Layout.GetFontFamily(pid));
        int famIdx = Array.IndexOf(fams, curFam); if (famIdx < 0) famIdx = 0;
        SetComboIndex(_fontCombo, famIdx);
        _fontPreview?.SetFamily(fams[famIdx]);
        if (_numTextSize != null) _numTextSize.Value = _app.Layout.GetSettingsFontSize(pid);
        UpdateFontInfo(pid);
        ApplyPaletteInPlace();
    }

    private void UpdateFontInfo(int? pid)
    {
        if (_lblFontInfo == null || _lblFontInfo.IsDisposed) return;
        _lblFontInfo.Text = Loc.T("Font family: ") + GoogleFonts.Normalize(_app.Layout.GetFontFamily(pid)) + ". " + Loc.T("Settings text size: ") + _app.Layout.GetSettingsFontSize(pid) + "%.";
    }

    private void BuildConnection(ref int y)
    {
        Pal p = P;
        // 0. What's new in 2.0 and beta feedback
        {
            Sec s = NewSection("What's new in 2.0", "Beta note: this is a test build of version 2.0.1. It may still have bugs. Your feedback helps fix problems before the final release.", y);
            AddBullet(s, "Free dashboard canvas: drag and resize cards and blocks anywhere.", p.Text);
            AddBullet(s, "New card types: quick stats, clock, distribution, ranking, multi-line, stacked area, vertical bar and threshold zones.", p.Text);
            AddBullet(s, "Card presets for CPU, thermals, fans, storage, gaming, processes and clock.", p.Text);
            AddBullet(s, "Undo and Redo for layout edits, plus a Windows installer backup with a Restore previous version shortcut.", p.Text);
            AddBullet(s, "Layout snapshots before editor and tablet syncs, with one-click restore in Settings → Import / Export.", p.Text);
            AddFlow(s,
                MkBtn("Copy diagnostics and recent logs", () => CopyBetaFeedback(), "primary"),
                MkLink("Report a problem", () => _app.OpenProblemReport()));
            AddPara(s, "Report a problem opens a new GitHub issue in your browser. Paste the copied text into the issue. The button copies the diagnostics report, the last 120 lines of companion.log and the last 30 lines of companion.log.old.", p.Muted, 11f);
            FinishSection(s, ref y);
        }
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
        // 1c. Windows startup
        {
            Sec s = NewSection("Start with Windows", "Start the companion at sign-in, minimized to the tray. The sensor bridge keeps serving the tablet.", y);
            _chkAutoStart = MkCheck("Start with Windows (in the tray)", AutoStart.IsEnabled(), v => SetStartWithWindows(v));
            _chkAutoStart.Height = 26;
            s.Stack.Controls.Add(_chkAutoStart);
            _lblAutoStart = MkLabel("", p.Muted, 12.5f, false, s.Width - 8);
            s.Stack.Controls.Add(_lblAutoStart);
            AddPara(s, "This uses a Windows logon task with administrator rights. Turn it off here to remove the task.", p.Muted, 11f);
            FinishSection(s, ref y);
            RefreshAutoStartLabel();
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
        // 4b. LAN access key
        {
            Sec s = NewSection("LAN access key (optional)", "When a key is set, the tablet and other devices on your network must enter it to connect. This PC and the local web dashboard are always allowed.", y);
            _tbAccessKey = MkText(_app.Bridge != null ? _app.Bridge.AccessKey : "", 260, "Leave empty = no key");
            AddRow(s, "Access key", _tbAccessKey);
            _lblAccessKey = MkLabel("", p.Muted, 12.5f, false, s.Width - 8);
            s.Stack.Controls.Add(_lblAccessKey);
            AddFlow(s,
                MkBtn("Save key", () => SaveAccessKey(), "primary"),
                MkBtn("Clear key", () => { if (_tbAccessKey != null) _tbAccessKey.Text = ""; SaveAccessKey(); }, "tonal"),
                MkBtn("Generate", () => { if (_tbAccessKey != null) _tbAccessKey.Text = NewAccessKey(); }, "secondary"));
            AddPara(s, "Set the same key in the tablet: tap the status pill at the top center, enter the key under the bridge address, then Save & Connect.", p.Muted, 11f);
            FinishSection(s, ref y);
            RefreshAccessKeyLabel();
        }
        // 5. Live updates
        {
            Sec s = NewSection("Live updates", null, y);
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = p.Card, Margin = new Padding(0) };
            flow.Controls.Add(FieldBox("Refresh interval (ms)", MkNum(_app.Layout.RefreshMs, 250, 60000, 250, v => { _app.Layout.RefreshMs = (int)v; _app.Worker.SetRefreshMs(_app.Layout.RefreshMs); _app.MarkEdited(); }, 96)));
            flow.Controls.Add(FieldBox("Chart points", MkNum(_app.Layout.ChartMaxPoints, 5, 300, 1, v => { _app.Layout.ChartMaxPoints = (int)v; _app.MarkEdited(); }, 96)));
            int si = 0; double best = 1e9;
            for (int i = 0; i < Model.SMOOTHNESS.Length; i++)
            {
                double d = Math.Abs(Model.SMOOTHNESS[i] - _app.Layout.ChartTension);
                if (d < best) { best = d; si = i; }
            }
            flow.Controls.Add(FieldBox("Chart smoothness", MkCombo(Model.SMOOTHNESS_LABELS, si, i => { _app.Layout.ChartTension = Model.SMOOTHNESS[i]; _app.MarkEdited(); }, 160)));
            s.Stack.Controls.Add(flow);
            AddPara(s, "Refresh interval (250-60000 ms) is how often live sensor values update on the tablet and in this PC. 250 ms is the fastest: 4 updates a second. Chart points is how many samples a chart keeps.", p.Muted, 11f);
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
            AddCheckRow(s, "Kiosk mode", "Hides editor hints and disables normal dashboard taps. Tap Edit layout to move cards and blocks. Touch and hold the clock to open Settings on the tablet.", _app.Layout.KioskMode, v => { _app.Layout.KioskMode = v; _app.MarkEdited(); });
            AddCheckRow(s, "Lock tablet editing", "Hides Edit layout on the Android tablet and shows a small Locked from PC note there. You can still edit on this PC.", _app.Layout.TabletEditLocked, v => { _app.Layout.TabletEditLocked = v; _app.MarkEdited(); });
            _lblTabletLock = MkLabel("", p.Muted, 11.5f, false, s.Width - 8);
            s.Stack.Controls.Add(_lblTabletLock);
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
        // 9. Diagnostics
        {
            Sec s = NewSection("Diagnostics", "Status for troubleshooting, a copy button and the log file. The log is saved as companion.log in the app data folder.", y);
            _tbDiagnostics = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = false,
                BackColor = p.CardSub, ForeColor = p.Text, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9.5f), Width = s.Width - 8, Height = 190,
                Margin = new Padding(0, 4, 0, 4),
            };
            _tbDiagnostics.Text = Diagnostics.BuildReport(_app);
            s.Stack.Controls.Add(_tbDiagnostics);
            AddFlow(s,
                MkBtn("Copy diagnostics", () => CopyDiagnostics(), "primary"),
                MkBtn("Refresh", () => RefreshDiagnostics(), "tonal"),
                MkBtn("Open log folder", () =>
                {
                    try
                    {
                        Directory.CreateDirectory(_app.DataDir);
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + _app.DataDir + "\"") { UseShellExecute = true });
                    }
                    catch { }
                }, "secondary"));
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
        string text = Loc.T(label);
        Font lf = F(11.5f, true);
        int tw = TextRenderer.MeasureText(text, lf, new Size(2000, 22), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + 8;
        int pw = Math.Max(c.Width + 8, tw + 8);
        var p = new Panel { Width = pw, Height = 60, Margin = new Padding(0, 0, 16, 0), BackColor = P.Card };
        var l = new Label { Text = text, AutoSize = false, Width = pw, Height = 22, ForeColor = P.Muted, BackColor = P.Card, Font = lf, Location = new Point(0, 0), AutoEllipsis = true };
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
        string descText = Loc.T(desc);
        Font df = F(11.5f);
        int descW = Math.Max(120, s.Width - 28);
        int descH = Math.Max(18, TextRenderer.MeasureText(descText, df, new Size(descW, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2);
        var l = new Label { Text = descText, AutoSize = false, Width = descW, Height = descH, ForeColor = p.Muted, BackColor = p.Card, Font = df, Location = new Point(26, 27) };
        panel.Height = 27 + descH + 3;
        panel.Controls.Add(cb);
        panel.Controls.Add(l);
        s.Stack.Controls.Add(panel);
    }

    // ── Connection helpers ───────────────────────────────────────────────────

    private void SetStartWithWindows(bool enable)
    {
        string exe = Environment.ProcessPath ?? "";
        string err;
        bool ok = enable ? AutoStart.Enable(exe, out err) : AutoStart.Disable(out err);
        Diagnostics.Write("Start with Windows " + (enable ? "enable" : "disable") + " -> " + (ok ? "ok" : "failed: " + err));
        if (!ok)
        {
            bool was = _loading;
            _loading = true;
            try { if (_chkAutoStart != null) _chkAutoStart.Checked = !enable; } finally { _loading = was; }
            if (_lblAutoStart != null)
            {
                _lblAutoStart.Text = Loc.T("Could not change the Start with Windows task: ") + err;
                _lblAutoStart.ForeColor = P.Danger;
            }
            _app.Toast(Loc.T("Start with Windows failed"));
            return;
        }
        RefreshAutoStartLabel();
        _app.Toast(enable ? Loc.T("Start with Windows is on") : Loc.T("Start with Windows is off"));
    }

    private void RefreshAutoStartLabel()
    {
        if (_lblAutoStart == null || _lblAutoStart.IsDisposed) return;
        bool on = AutoStart.IsEnabled();
        _lblAutoStart.Text = Loc.T("Status: ") + (on ? Loc.T("On (starts in the tray at sign-in)") : Loc.T("Off"));
        _lblAutoStart.ForeColor = on ? P.Success : P.Muted;
        if (_chkAutoStart != null && !_chkAutoStart.IsDisposed && _chkAutoStart.Checked != on)
        {
            bool was = _loading;
            _loading = true;
            try { _chkAutoStart.Checked = on; } finally { _loading = was; }
        }
    }

    private static string NewAccessKey()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var rnd = Random.Shared;
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 10; i++) sb.Append(chars[rnd.Next(chars.Length)]);
        return sb.ToString();
    }

    private void SaveAccessKey()
    {
        if (_app.Bridge == null)
        {
            _app.Toast(Loc.T("The sensor bridge is not running."));
            return;
        }
        string key = _tbAccessKey != null ? _tbAccessKey.Text.Trim() : "";
        _app.Bridge.SetAccessKey(key);
        Diagnostics.Write("LAN access key " + (key.Length > 0 ? "set" : "cleared"));
        RefreshAccessKeyLabel();
        _app.Toast(key.Length > 0 ? Loc.T("LAN access key saved") : Loc.T("LAN access key cleared"));
    }

    private void RefreshAccessKeyLabel()
    {
        if (_lblAccessKey == null || _lblAccessKey.IsDisposed) return;
        bool on = _app.Bridge != null && _app.Bridge.AccessKey.Length > 0;
        _lblAccessKey.Text = Loc.T("Status: ") + (on ? Loc.T("On (LAN devices need the key)") : Loc.T("Off (any device on the LAN can connect)"));
        _lblAccessKey.ForeColor = on ? P.Success : P.Muted;
    }

    private void CopyDiagnostics()
    {
        try
        {
            string text = Diagnostics.BuildReport(_app);
            if (_tbDiagnostics != null && !_tbDiagnostics.IsDisposed) _tbDiagnostics.Text = text;
            Clipboard.SetText(text);
            _app.Toast(Loc.T("Diagnostics copied"));
        }
        catch (Exception ex)
        {
            _app.Toast(Loc.T("Copy failed: ") + ex.Message);
        }
    }

    private void CopyBetaFeedback()
    {
        try
        {
            string text = Diagnostics.BuildFeedbackReport(_app);
            Clipboard.SetText(text);
            _app.Toast(Loc.T("Diagnostics and recent logs copied"));
        }
        catch (Exception ex)
        {
            _app.Toast(Loc.T("Copy failed: ") + ex.Message);
        }
    }

    private void RefreshDiagnostics()
    {
        if (_tbDiagnostics == null || _tbDiagnostics.IsDisposed) return;
        _tbDiagnostics.Text = Diagnostics.BuildReport(_app);
    }

    private static void SetLabel(Label l, string text, Color col)
    {
        if (l == null || l.IsDisposed) return;
        if (l.Text != text) l.Text = text;
        if (l.ForeColor.ToArgb() != col.ToArgb()) l.ForeColor = col;
    }

    public void RefreshConnectionFields()
    {
        if (_loading) return;
        if (_tbIp != null && !_tbIp.Focused && _tbIp.Text != _app.IpDraft) _tbIp.Text = _app.IpDraft;
        Pal p = P;
        if (_lblFind != null)
        {
            if (_app.FindPending) SetLabel(_lblFind, Loc.T("Searching for the bridge…"), p.Muted);
            else if (_app.FindStatusText.Length > 0) SetLabel(_lblFind, _app.FindStatusText, _app.FindStatusOk ? p.Success : p.Danger);
            else SetLabel(_lblFind, "", p.Muted);
        }
        if (_lblTest != null)
        {
            if (_app.TestPending) SetLabel(_lblTest, Loc.T("Testing connection…"), p.Muted);
            else if (_app.TestStatusText.Length > 0) SetLabel(_lblTest, _app.TestStatusText, _app.TestStatusOk ? p.Success : p.Danger);
            else SetLabel(_lblTest, "", p.Muted);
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
        RefreshTabletLockLabel();
    }

    public void RefreshTabletLockLabel()
    {
        if (_lblTabletLock == null || _lblTabletLock.IsDisposed) return;
        Pal p = P;
        DeviceInfo d = _app.Device;
        if (d == null)
        {
            _lblTabletLock.Text = Loc.T("Tablet lock state: no tablet connected");
            _lblTabletLock.ForeColor = p.Muted;
        }
        else if (!d.HasEditLock)
        {
            _lblTabletLock.Text = Loc.T("Tablet lock state: not reported (update the tablet app)");
            _lblTabletLock.ForeColor = p.Muted;
        }
        else if (d.EditLocked)
        {
            _lblTabletLock.Text = "● " + Loc.T("Tablet lock state: editing locked from PC");
            _lblTabletLock.ForeColor = p.Success;
        }
        else
        {
            _lblTabletLock.Text = "○ " + Loc.T("Tablet lock state: editing unlocked");
            _lblTabletLock.ForeColor = p.Muted;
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
                string nm = (s.Name ?? "").Trim();
                string grp = (s.Group ?? "").Trim();
                string unit = (s.Unit ?? "").Trim();
                string label = nm.Length > 0 ? nm : grp;
                if (unit.Length > 0) label += $" ({unit})";
                if (grp.Length > 0 && nm.Length > 0) label += $" · {grp}";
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
                    SetLabel(_lblBridge1, $"● {Loc.T("Server running on port ")}{_app.Bridge.Port} · {Loc.T("sensors: ")}{_app.Bridge.Current().Count}", p.Success);
                    SetLabel(_lblBridge2, $"{Loc.T("Tablet address: ")}{BridgeServer.PrimaryIp()}:{_app.Bridge.Port}", p.Text);
                    SetLabel(_lblBridge3, $"{Loc.Status(_app.Bridge.NativeStatus)} · {Loc.Status(_app.Bridge.PawnioStatus)} · {Loc.Status(_app.Bridge.FpsStatus)}", p.Muted);
                }
                else
                {
                    string err = _app.BridgeError.Length > 0 ? _app.BridgeError : Loc.T("The sensor bridge is not running.");
                    SetLabel(_lblBridge1, "● " + err, p.Danger);
                    SetLabel(_lblBridge2, "", p.Text);
                    SetLabel(_lblBridge3, "", p.Muted);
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
            if (_app.SettingsTab == 3 && _profilesTailBuilt) RefreshProfilesTail();
        }
    }

    // ── Appearance ───────────────────────────────────────────────────────────

    private Sec AddDashboardSelector(ref int y)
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
            if (_app.SettingsTab == 1 && _themeCombo != null) RefreshAppearanceForDashboard();
            else if (_app.SettingsTab == 2 && _cardsBodyBuilt) RefreshCardsBody();
            else Rebuild();
        }, 300);
        AddRow(s, "Dashboard", combo);
        FinishSection(s, ref y);
        return s;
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
            var presetNames = ThemePresetNames(pid, out int presetIdx, out int themeOffset);
            _themeOffset = themeOffset;
            Color[] CurrentSwatches()
            {
                string[] def = Model.PresetColors(Model.PRESETS[0]);
                var arr = new Color[Model.THEME_KEYS.Length];
                int? curPid = Pid;
                for (int k = 0; k < arr.Length; k++) arr[k] = Theme.ParseHex(_app.Layout.ThemeColor(curPid, Model.THEME_KEYS[k], def[k]), Color.Black);
                return arr;
            }
            _themeCombo = new Dropdown(presetNames.ToArray(), presetIdx < 0 ? 0 : presetIdx + themeOffset, p, 300) { Height = 34 };
            _themeCombo.Font = F(13.5f);
            _themeCombo.SwatchesFor = i =>
            {
                int pi = i - _themeOffset;
                if (pi < 0 || pi >= Model.PRESETS.Length) return CurrentSwatches();
                return Model.PresetColors(Model.PRESETS[pi]).Select(h => Theme.ParseHex(h, Color.Black)).ToArray();
            };
            _themeCombo.SelectedIndexChanged += (_, _) =>
            {
                if (_loading) return;
                int pi = _themeCombo.SelectedIndex - _themeOffset;
                if (pi < 0 || pi >= Model.PRESETS.Length) return;
                int? curPid = Pid;
                _app.Layout.ApplyPreset(curPid, Model.PRESETS[pi].Key);
                _app.MarkEdited();
                RefreshThemeComboItems(curPid);
                SetComboIndex(_cardStyleCombo, Array.IndexOf(CARD_STYLE_KEYS, _app.Layout.GetCardStyle(curPid)));
                SetComboIndex(_bgStyleCombo, Array.IndexOf(BG_STYLE_KEYS, _app.Layout.GetBgStyle(curPid)));
                _themePreview?.Update(Model.PRESETS[pi], _app.Layout, curPid);
                _themeSwatches?.Invalidate();
                RefreshColorChips(curPid);
                ApplyPaletteInPlace();
            };
            AddRow(s, "Theme", _themeCombo);
            Preset selPreset = presetIdx >= 0 ? Model.PRESETS[presetIdx] : null;
            _themePreview = new ThemePreview(selPreset, _app.Layout, pid, p) { Height = 150, Width = Math.Max(200, s.Width - 250 - 6) };
            AddRow(s, "Preview", _themePreview);
            _themeSwatches = new ThemeSwatches(_app.Layout, pid, p);
            AddRow(s, "Current colors", _themeSwatches);
            AddPara(s, "A preset also sets the card style (Glass for glass presets) and the background style. Fine-tune them below, or pick custom colors in Colors.", p.Muted, 11.5f);
            FinishSection(s, ref y);
        }
        // UI style
        {
            Sec s = NewSection("UI Style", "Liquid Glass: clear glass cards with a bright rim. Material You: colors from your wallpaper and the system dark mode. HUD: dark glass panels with thin borders, colored uppercase titles and clean charts without axes.", y);
            string[] cs = { "Solid", "Glass", "Outline", "Liquid Glass", "Material You", "HUD" };
            int csi = Array.IndexOf(CARD_STYLE_KEYS, _app.Layout.GetCardStyle(pid)); if (csi < 0) csi = 0;
            _cardStyleCombo = MkCombo(cs, csi, i =>
            {
                int? curPid = Pid;
                _app.Layout.SetCardStyle(curPid, CARD_STYLE_KEYS[i]);
                _app.MarkEdited();
                RefreshThemePreview(curPid);
                ApplyPaletteInPlace();
            }, 220);
            AddRow(s, "Card style", _cardStyleCombo);
            string[] bsLabels = { "Solid", "Gradient", "Glow", "Aurora", "Tonal", "Wallpaper image" };
            int bsi = Array.IndexOf(BG_STYLE_KEYS, _app.Layout.GetBgStyle(pid)); if (bsi < 0) bsi = 0;
            _bgStyleCombo = MkCombo(bsLabels, bsi, i =>
            {
                _app.Layout.SetBgStyle(Pid, BG_STYLE_KEYS[i]);
                _app.MarkEdited();
            }, 220);
            AddRow(s, "Background style", _bgStyleCombo);
            _numTransparency = MkNum(_app.Layout.GetCardTransparency(pid), 0, 100, 5, v =>
            {
                _app.Layout.SetCardTransparency(Pid, (int)v);
                _app.MarkEdited();
                ApplyPaletteInPlace();
            });
            AddRow(s, "Card transparency (%)", _numTransparency);
            AddFlow(s,
                MkBtn("Choose wallpaper image…", () =>
                {
                    if (!_app.RerasterizeWallpaperFromPicker()) return;
                    int? curPid = Pid;
                    SetComboIndex(_bgStyleCombo, Array.IndexOf(BG_STYLE_KEYS, _app.Layout.GetBgStyle(curPid)));
                    RefreshThemePreview(curPid);
                    ApplyPaletteInPlace();
                }, "tonal"),
                MkBtn("Remove wallpaper", () =>
                {
                    int? curPid = Pid;
                    try
                    {
                        string wp = ThemeExtra.WallpaperPath(_app.DataDir);
                        if (File.Exists(wp)) File.Delete(wp);
                    }
                    catch { }
                    _app.LoadWallpaper();
                    if (_app.Layout.GetBgStyle(curPid) == "image") _app.Layout.SetBgStyle(curPid, "solid");
                    _app.MarkEdited();
                    _app.Toast(Loc.T("Wallpaper removed"));
                    SetComboIndex(_bgStyleCombo, Array.IndexOf(BG_STYLE_KEYS, _app.Layout.GetBgStyle(curPid)));
                    RefreshThemePreview(curPid);
                    ApplyPaletteInPlace();
                }, "secondary"));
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
                    int? curPid = Pid;
                    _app.Layout.ThemeMut(curPid)[capturedKey] = hex;
                    _app.Layout.SetThemePreset(curPid, "");
                    _app.MarkEdited();
                    RefreshThemeComboItems(curPid);
                    RefreshThemePreview(curPid);
                    RefreshColorChips(curPid);
                    ApplyPaletteInPlace();
                });
                _colorChips.Add((key, btn));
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
            _fontCombo = new Dropdown(fams, famIdx, p, 280) { Height = 34 };
            _fontCombo.Font = F(13.5f);
            _fontCombo.ItemFont = i => GoogleFonts.CreateFont(fams[i], 13.5f, false);
            _fontCombo.SelectedIndexChanged += (_, _) =>
            {
                if (_loading) return;
                int? curPid = Pid;
                string fam = fams[_fontCombo.SelectedIndex];
                _app.Layout.SetFontFamily(curPid, fam);
                _app.MarkEdited();
                _fontPreview?.SetFamily(fam);
                UpdateFontInfo(curPid);
            };
            AddRow(s, "Font", _fontCombo);
            _fontPreview = new FontPreview(fams[famIdx], p) { Height = 96, Width = Math.Max(200, s.Width - 250 - 6) };
            AddRow(s, "Preview", _fontPreview);
            _lblFontInfo = MkLabel("", p.Muted, 11.5f, false, s.Width - 8);
            _lblFontInfo.Margin = new Padding(0, 2, 0, 2);
            s.Stack.Controls.Add(_lblFontInfo);
            UpdateFontInfo(pid);
            _numTextSize = MkNum(_app.Layout.GetSettingsFontSize(pid), 50, 200, 5, v =>
            {
                int? curPid = Pid;
                _app.Layout.SetSettingsFontSize(curPid, (int)v);
                _app.MarkEdited();
                UpdateFontInfo(curPid);
            });
            AddRow(s, "Text size (%)", _numTextSize);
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
            var orderRows = new List<TopBarOrderRow>();
            void RefreshOrderRows()
            {
                for (int k = 0; k < orderRows.Count; k++)
                {
                    TopBarOrderRow row = orderRows[k];
                    row.Pos.Text = Loc.T("Position ") + (k + 1);
                    row.Name.Text = Loc.T(Model.TopBarItemLabel(row.Token));
                    row.Left.Enabled = k > 0;
                    row.Right.Enabled = k < orderRows.Count - 1;
                }
            }
            void MoveItem(TopBarOrderRow row, int dir)
            {
                int idx = orderRows.IndexOf(row);
                int j = idx + dir;
                if (idx < 0 || j < 0 || j >= orderRows.Count) return;
                (orderRows[idx].Token, orderRows[j].Token) = (orderRows[j].Token, orderRows[idx].Token);
                _app.Layout.TopBarOrder = string.Join(",", orderRows.Select(r => r.Token));
                _app.MarkEdited();
                RefreshOrderRows();
                RefreshPreview();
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
                var posRow = new Panel { Width = s.Width, Height = 36, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
                var posLbl = new Label
                {
                    Text = Loc.T("Position ") + (oi + 1), AutoSize = false, Width = 250, Height = 34, TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = p.Text, BackColor = p.Card, Font = F(12.5f), Location = new Point(0, 1), AutoEllipsis = true,
                };
                var rowFlow = new FlowLayoutPanel
                {
                    FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = false, Width = 260, Height = 34,
                    BackColor = p.Card, Margin = new Padding(0), Padding = new Padding(0), Location = new Point(250, 1),
                };
                var lblItem = MkLabel(Loc.T(Model.TopBarItemLabel(token)), p.Text, 12.5f, true);
                lblItem.AutoSize = false;
                lblItem.Width = 150;
                lblItem.Height = 32;
                lblItem.TextAlign = ContentAlignment.MiddleLeft;
                lblItem.Margin = new Padding(0, 0, 8, 0);
                var entry = new TopBarOrderRow { Token = token, Pos = posLbl, Name = lblItem };
                var bLeft = MkBtn("◀", () => MoveItem(entry, -1), "secondary", 40);
                bLeft.Enabled = oi > 0;
                bLeft.Margin = new Padding(0, 0, 6, 0);
                var bRight = MkBtn("▶", () => MoveItem(entry, 1), "secondary", 40);
                bRight.Enabled = oi < orderList.Count - 1;
                bRight.Margin = new Padding(0, 0, 0, 0);
                entry.Left = bLeft;
                entry.Right = bRight;
                rowFlow.Controls.Add(lblItem);
                rowFlow.Controls.Add(bLeft);
                rowFlow.Controls.Add(bRight);
                posRow.Controls.Add(posLbl);
                posRow.Controls.Add(rowFlow);
                s.Stack.Controls.Add(posRow);
                orderRows.Add(entry);
            }
            FinishSection(s, ref y);
        }
    }

    // ── Cards ────────────────────────────────────────────────────────────────

    private PageDef CurrentCardsPage() => _app.Layout.FindPage(Pid, _app.CardsPageId);

    private void UpdatePageChips()
    {
        int? pid = Pid;
        string def = _app.Layout.GetDefaultPageId(pid);
        foreach (var (id, btn) in _pageChips)
        {
            if (btn == null || btn.IsDisposed) continue;
            PageDef pg = _app.Layout.FindPage(pid, id);
            btn.Kind = id == _app.CardsPageId ? "tonal" : "secondary";
            string label = (id == def ? "★ " : "") + Loc.T(pg?.Name ?? "");
            if (btn.Text != label)
            {
                btn.Text = label;
                btn.Width = UiButton.Measure(label, btn.Font);
            }
        }
    }

    private void UpdatePageActionButtons()
    {
        int? pid = Pid;
        PageDef pg = CurrentCardsPage();
        if (pg == null) return;
        string def = _app.Layout.GetDefaultPageId(pid);
        if (_btnPageDefault != null) _btnPageDefault.Visible = pg.Id == def;
        if (_btnPageSetDefault != null) _btnPageSetDefault.Visible = pg.Id != def;
        if (_btnPageDelete != null) _btnPageDelete.Visible = _app.Layout.PagesOf(pid).Count > 1;
        _pageActionFlow?.PerformLayout();
    }

    private void SelectCardsPage(string pageId)
    {
        if (string.IsNullOrEmpty(pageId)) return;
        _app.CardsPageId = pageId;
        if (_app.SettingsTab != 2 || _tbPageName == null || _lblPageTitle == null)
        {
            Rebuild();
            return;
        }
        PageDef pg = CurrentCardsPage();
        if (pg == null) { Rebuild(); return; }
        _loading = true;
        try { _tbPageName.Text = Loc.T(pg.Name); } finally { _loading = false; }
        _lblPageTitle.Text = Loc.T("Selected page: ") + Loc.T(pg.Name);
        UpdatePageActionButtons();
        UpdatePageChips();
        RefreshCardsListSection();
    }

    private void SetDefaultCardsPage()
    {
        PageDef pg = CurrentCardsPage();
        if (pg == null) return;
        _app.Layout.SetDefaultPageId(Pid, pg.Id);
        _app.MarkEdited();
        UpdatePageActionButtons();
        UpdatePageChips();
    }

    private void DeleteCardsPage()
    {
        int? pid = Pid;
        PageDef active = CurrentCardsPage();
        if (active == null) return;
        var pages = _app.Layout.PagesOf(pid);
        var res = MessageBox.Show(this, string.Format(Loc.T("Delete \"{0}\"?\n\nCards on this page will move to the default page."), active.Name), Loc.T("Delete page"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
        if (res != DialogResult.OK) return;
        string def = _app.Layout.GetDefaultPageId(pid);
        if (def == active.Id) def = pages.FirstOrDefault(pg => pg.Id != active.Id)?.Id ?? "";
        foreach (CardSpec c in _app.Layout.CardsOf(pid)) if (c.PageId == active.Id) c.PageId = def;
        pages.RemoveAll(pg => pg.Id == active.Id);
        if (def.Length > 0) _app.Layout.SetDefaultPageId(pid, def);
        _app.CardsPageId = def;
        _app.MarkEdited();
        Rebuild();
    }

    private Sec BuildCardsListSection(ref int y, int? pid, string pageId)
    {
        Sec s = NewSection("Cards on this page", "Use the arrows to change the order of legacy cards. Edit opens the full card editor. Drag and resize cards directly on the dashboard in Edit layout mode.", y);
        Pal p = s.P;
        List<int> idxs = _app.Layout.CardsForPage(pid, pageId);
        if (idxs.Count == 0) AddPara(s, "No cards on this page yet. Add a card above, or select another page.", p.Muted, 12f);
        for (int pos = 0; pos < idxs.Count; pos++)
        {
            int ci = idxs[pos];
            CardSpec card = _app.Layout.CardsOf(pid)[ci];
            string rowTitle = $"{ci + 1}. {(string.IsNullOrEmpty(card.Title) ? Loc.T("Card") : DashCanvas.CleanText(card.Title))}";
            string where = card.HasRect ? $"x {card.X:0}, y {card.Y:0} · {card.W:0}×{card.H:0} px" : Loc.T("auto grid");
            string rowDims = $"{where}  ·  {card.Charts.Count} {Loc.T("charts")}  ·  {card.Sensors.Count} {Loc.T("sensors")}";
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
        return s;
    }

    private void RefreshCardsListSection()
    {
        if (!_cardsListBuilt || _cardsListSec == null || _cardsListSec.Panel == null || _cardsListSec.Panel.IsDisposed) return;
        bool wasInPlace = _inPlaceUpdate;
        _inPlaceUpdate = true;
        try
        {
            Control old = _cardsListSec.Panel;
            _content.Controls.Remove(old);
            old.Dispose();
            int y = _cardsListY;
            _cardsListSec = BuildCardsListSection(ref y, Pid, _app.CardsPageId);
            _content.PerformLayout();
        }
        finally { _inPlaceUpdate = wasInPlace; }
    }

    private void RefreshCardsBody()
    {
        if (_app.SettingsTab != 2 || !_cardsBodyBuilt || _cardsSelectorPanel == null || _cardsSelectorPanel.IsDisposed)
        {
            Rebuild();
            return;
        }
        bool redraw = _content.IsHandleCreated && _content.Visible;
        int keepScroll = Math.Max(0, -_content.AutoScrollPosition.Y);
        bool wasInPlace = _inPlaceUpdate;
        _inPlaceUpdate = true;
        _content.SuspendLayout();
        try
        {
            if (redraw) SendMessage(_content.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            foreach (Control c in _content.Controls.Cast<Control>().ToList())
            {
                if (c == _cardsSelectorPanel) continue;
                _content.Controls.Remove(c);
                c.Dispose();
            }
            _pageChips.Clear();
            _tbPageName = null;
            _lblPageTitle = null;
            _btnPageDefault = _btnPageSetDefault = _btnPageDelete = null;
            _pageActionFlow = null;
            _cardsListSec = null;
            _cardsListY = 0;
            _cardsListBuilt = false;
            ApplyPaletteInPlace();
            int y = _cardsBodyY;
            BuildCardsBody(ref y);
        }
        finally
        {
            _content.ResumeLayout(true);
            if (keepScroll > 0) _content.AutoScrollPosition = new Point(0, keepScroll);
            if (redraw && _content.IsHandleCreated)
            {
                SendMessage(_content.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                _content.Invalidate(true);
                _content.Update();
            }
            _inPlaceUpdate = wasInPlace;
        }
    }

    private void BuildCards(ref int y)
    {
        Sec dash = AddDashboardSelector(ref y);
        _cardsSelectorPanel = dash.Panel;
        _cardsBodyY = y;
        _cardsBodyBuilt = true;
        BuildCardsBody(ref y);
    }

    private void BuildCardsBody(ref int y)
    {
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
                string capturedId = pg.Id;
                var b = MkBtn(label, () => SelectCardsPage(capturedId), pg.Id == pageId ? "tonal" : "secondary");
                _pageChips.Add((pg.Id, b));
                fl.Controls.Add(b);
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
            bool isDefault = active.Id == defaultPage;
            Sec s = NewSection(Loc.T("Selected page: ") + Loc.T(active.Name), null, y);
            _lblPageTitle = s.Title;
            _tbPageName = MkText(Loc.T(active.Name), 280, "Page name");
            _tbPageName.TextChanged += (_, _) =>
            {
                if (_loading) return;
                PageDef cur = CurrentCardsPage();
                if (cur == null) return;
                string v = _tbPageName.Text.Trim();
                if (v.Length > 0)
                {
                    cur.Name = v;
                    _app.MarkEdited();
                    if (_lblPageTitle != null) _lblPageTitle.Text = Loc.T("Selected page: ") + Loc.T(cur.Name);
                    UpdatePageChips();
                }
            };
            AddRow(s, "Page name", _tbPageName);
            _pageActionFlow = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Width = s.Width, BackColor = p.Card, Margin = new Padding(0, 4, 0, 2), Padding = new Padding(0),
            };
            _btnPageDefault = MkBtn("★ Default page", () => { }, "tonal");
            _btnPageDefault.Visible = isDefault;
            _btnPageSetDefault = MkBtn("Set as default", SetDefaultCardsPage, "secondary");
            _btnPageSetDefault.Visible = !isDefault;
            _btnPageDelete = MkBtn("Delete page", DeleteCardsPage, "danger");
            _btnPageDelete.Visible = pages.Count > 1;
            _pageActionFlow.Controls.Add(_btnPageDefault);
            _pageActionFlow.Controls.Add(_btnPageSetDefault);
            _pageActionFlow.Controls.Add(_btnPageDelete);
            s.Stack.Controls.Add(_pageActionFlow);
            AddDivider(s);
            AddRow(s, "Auto-rotate pages every (seconds, 0 = off)", MkNum(_app.Layout.GetPageRotateSec(pid), 0, 3600, 5, v =>
            {
                int val = v == 0 ? 0 : Math.Max((int)v, 5);
                _app.Layout.SetPageRotateSec(Pid, val);
                _app.MarkEdited();
            }));
            AddPara(s, "Auto-rotation moves to the next page after the given number of seconds. Values below 5 seconds are raised to 5.", p.Muted, 11f);
            FinishSection(s, ref y);
        }
        // Add cards
        {
            Sec s = NewSection("Add cards", "New cards are added to the selected page. Open the card editor to choose sensors, charts, layout and colors. Presets build a card automatically from the available sensors.", y);
            AddFlow(s, MkBtn("+ Add Card", () =>
            {
                int? pidNow = Pid;
                var pagesNow = _app.Layout.PagesOf(pidNow);
                string pgid = _app.CardsPageId;
                if (_app.Layout.FindPage(pidNow, pgid) == null)
                {
                    pgid = pagesNow.Count == 0 ? Model.NewId("page_") : _app.Layout.GetDefaultPageId(pidNow);
                    if (pagesNow.Count == 0)
                    {
                        pagesNow.Add(new PageDef { Id = pgid, Name = Loc.T("Main") });
                        _app.Layout.SetDefaultPageId(pidNow, pgid);
                    }
                    _app.CardsPageId = pgid;
                }
                CardSpec card = CardSpec.NewAdded(pgid);
                double cw = Math.Min(760, Math.Max(160, _app.Layout.Width * 0.45));
                double chh = Math.Min(420, Math.Max(100, _app.Layout.Height * 0.4));
                double cx = Math.Clamp(Math.Round(_app.Layout.Width * 0.05), 0, Math.Max(0, _app.Layout.Width - cw));
                double cy = Math.Clamp(_app.Layout.TopBarHeight + 24.0, 0, Math.Max(0, _app.Layout.Height - chh));
                card.SetRect(cx, cy, cw, chh);
                _app.Layout.CardsOf(pidNow).Add(card);
                _app.MarkEdited();
                _app.OpenCardEditor(card.Id, true);
            }, "primary"),
            MkBtn("CPU overview", () => AddPresetCard("cpu_overview"), "secondary"),
            MkBtn("CPU core usage", () => AddPresetCard("cpu_cores"), "secondary"),
            MkBtn("Thermals", () => AddPresetCard("thermals"), "secondary"),
            MkBtn("Fans", () => AddPresetCard("fans"), "secondary"),
            MkBtn("Storage & network", () => AddPresetCard("storage_network"), "secondary"),
            MkBtn("Gaming", () => AddPresetCard("gaming"), "secondary"),
            MkBtn("Process leaderboard", () => AddPresetCard("processes"), "secondary"),
            MkBtn("Clock", () => AddPresetCard("clock"), "secondary"));
            FinishSection(s, ref y);
        }
        // Cards list
        _cardsListY = y;
        _cardsListSec = BuildCardsListSection(ref y, pid, pageId);
        _cardsListBuilt = true;
    }

    // ── Card presets ─────────────────────────────────────────────────────────

    private void AddPresetCard(string kind)
    {
        if (kind != "clock" && _app.Bridge == null)
        {
            _app.Toast(Loc.T("Sensors are not available yet."));
            return;
        }
        var catalog = (_app.Bridge?.SensorCatalogCopy() ?? new List<SensorEntry>())
            .GroupBy(x => x.Id).Select(g => g.First())
            .Where(x => !string.IsNullOrEmpty(x.Id)).ToList();
        var charts = new List<ChartSpec>();
        string[] palette = { "#38bdf8", "#fb7185", "#f59e0b", "#34d399", "#a78bfa", "#22d3ee" };
        string title = kind switch
        {
            "cpu_overview" => "CPU overview",
            "cpu_cores" => "CPU core usage",
            "thermals" => "Thermals",
            "fans" => "Fans",
            "storage_network" => "Storage & network",
            "gaming" => "Gaming",
            "processes" => "Process leaderboard",
            _ => "Clock",
        };
        static bool Has(SensorEntry s, string word) => ((s.Name ?? "") + " " + (s.Group ?? "")).ToLowerInvariant().Contains(word);
        static bool IsTemp(SensorEntry s) => (s.Unit ?? "").Contains("°C") || (s.Unit ?? "").Contains("°F") || Has(s, "temp");
        static bool IsPower(SensorEntry s) => (s.Unit ?? "").Trim().Equals("W", StringComparison.OrdinalIgnoreCase) || Has(s, "power");
        void Add(SensorEntry s, string chartTitle, string displayType, int colorIndex)
        {
            if (s == null) return;
            var c = ChartSpec.NewAdded();
            c.Title = chartTitle;
            c.SensorId = s.Id;
            c.DisplayType = displayType;
            c.Color = palette[colorIndex % palette.Length];
            c.Decimals = displayType == "stats" || displayType == "bar" ? 1 : 1;
            charts.Add(c);
        }
        int count = 0;
        switch (kind)
        {
            case "cpu_overview":
            {
                var usage = catalog.FirstOrDefault(s => (s.Unit ?? "").Contains("%") && Has(s, "cpu") && (Has(s, "total") || Has(s, "usage") || Has(s, "package") || Has(s, "load")) && !Has(s, "core") && !Has(s, "thread"))
                    ?? catalog.FirstOrDefault(s => (s.Unit ?? "").Contains("%") && Has(s, "cpu"));
                var temp = catalog.FirstOrDefault(s => IsTemp(s) && (Has(s, "cpu") || Has(s, "package")));
                var power = catalog.FirstOrDefault(s => IsPower(s) && (Has(s, "cpu") || Has(s, "package")));
                Add(usage, Loc.T("CPU Usage"), "stats", 0);
                Add(temp, Loc.T("CPU Temperature"), "gauge", 1);
                Add(power, Loc.T("CPU Power"), "gauge", 2);
                break;
            }
            case "cpu_cores":
            {
                var cores = catalog.Where(s => (s.Unit ?? "").Contains("%") && Has(s, "core") && (Has(s, "usage") || Has(s, "load") || Has(s, "thread")))
                    .GroupBy(s => s.Id).Select(g => g.First())
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var s in cores)
                {
                    string nm = (s.Name ?? "").Trim();
                    if (nm.EndsWith(" usage", StringComparison.OrdinalIgnoreCase)) nm = nm[..^6].TrimEnd();
                    Add(s, nm.Length > 0 ? nm : Loc.T("Core"), "bar", count);
                    count++;
                }
                break;
            }
            case "thermals":
            {
                foreach (var s in catalog.Where(IsTemp).GroupBy(s => s.Id).Select(g => g.First())
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Take(8))
                {
                    Add(s, (s.Name ?? "").Trim(), "gauge", count);
                    count++;
                }
                break;
            }
            case "fans":
            {
                foreach (var s in catalog.Where(s => (s.Unit ?? "").IndexOf("RPM", StringComparison.OrdinalIgnoreCase) >= 0 || Has(s, "fan"))
                    .GroupBy(s => s.Id).Select(g => g.First())
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Take(8))
                {
                    Add(s, (s.Name ?? "").Trim(), "bar", count);
                    count++;
                }
                break;
            }
            case "storage_network":
            {
                var drives = catalog.Where(s => (s.Unit ?? "").Contains("%") && (Has(s, "drive") || Has(s, "disk") || Has(s, "ssd") || Has(s, "nvme") || Has(s, "volume") || Has(s, "storage")))
                    .GroupBy(s => s.Id).Select(g => g.First()).Take(2);
                foreach (var s in drives) { Add(s, (s.Name ?? "").Trim(), "bar", 4 + count); count++; }
                var net = catalog.Where(s => Has(s, "network") && (Has(s, "download") || Has(s, "receive") || Has(s, "upload") || Has(s, "send")))
                    .GroupBy(s => s.Id).Select(g => g.First()).Take(2);
                foreach (var s in net) { Add(s, (s.Name ?? "").Trim(), "chart", 3 + count); count++; }
                break;
            }
            case "gaming":
            {
                var gpuUsage = catalog.FirstOrDefault(s => (s.Unit ?? "").Contains("%") && Has(s, "gpu") && (Has(s, "usage") || Has(s, "load") || Has(s, "total")));
                var gpuTemp = catalog.FirstOrDefault(s => IsTemp(s) && Has(s, "gpu"));
                var gpuPower = catalog.FirstOrDefault(s => IsPower(s) && Has(s, "gpu"));
                var fps = catalog.FirstOrDefault(s => Has(s, "fps") || Has(s, "framerate"));
                Add(gpuUsage, Loc.T("GPU Usage"), "gauge", 0);
                Add(gpuTemp, Loc.T("GPU Temperature"), "gauge", 1);
                Add(gpuPower, Loc.T("GPU Power"), "gauge", 2);
                Add(fps, Loc.T("FPS"), "stats", 3);
                break;
            }
            case "processes":
            {
                var cpu = catalog.FirstOrDefault(s => (s.Unit ?? "").Contains("%") && Has(s, "cpu") && (Has(s, "total") || Has(s, "usage") || Has(s, "package") || Has(s, "load")) && !Has(s, "core") && !Has(s, "thread"))
                    ?? catalog.FirstOrDefault(s => (s.Unit ?? "").Contains("%") && Has(s, "cpu"));
                var c = ChartSpec.NewAdded();
                c.Title = Loc.T("Top processes");
                c.SensorId = cpu != null ? cpu.Id : "";
                c.DisplayType = "ranking";
                c.TopProcesses = "cpu";
                c.Color = palette[0];
                charts.Add(c);
                break;
            }
            case "clock":
            {
                var c = ChartSpec.NewAdded();
                c.Title = Loc.T("Clock");
                c.SensorId = "";
                c.DisplayType = "clock";
                c.Color = palette[0];
                charts.Add(c);
                break;
            }
        }
        if (charts.Count == 0)
        {
            _app.Toast(Loc.T("No matching sensors found for this preset."));
            return;
        }
        double layoutW = Math.Max(800, _app.Layout.Width), layoutH = Math.Max(600, _app.Layout.Height);
        int cols = kind == "cpu_cores" ? Math.Min(4, Math.Max(1, (int)Math.Ceiling(Math.Sqrt(charts.Count)))) : Math.Min(3, charts.Count);
        int rows = (int)Math.Ceiling(charts.Count / (double)Math.Max(1, cols));
        double cw, chh;
        if (kind == "clock") { cw = Math.Min(480, layoutW * 0.3); chh = Math.Min(240, layoutH * 0.3); }
        else if (kind == "cpu_cores") { cw = Math.Min(layoutW * 0.62, 260 + cols * 190); chh = Math.Min(layoutH * 0.72, 110 + rows * 92); }
        else { cw = Math.Min(760, layoutW * 0.48); chh = Math.Min(layoutH * 0.42, 260 + Math.Max(1, rows) * 40); }
        CardSpec card = AddPresetCardToPage(Loc.T(title), cw, chh);
        card.ChartLayout = "side";
        card.Charts.AddRange(charts);
        _app.MarkEdited();
        _app.Toast(Loc.T("Preset added."));
        Rebuild();
    }

    private CardSpec AddPresetCardToPage(string title, double cw, double chh)
    {
        int? pidNow = Pid;
        var pagesNow = _app.Layout.PagesOf(pidNow);
        string pgid = _app.CardsPageId;
        if (_app.Layout.FindPage(pidNow, pgid) == null)
        {
            pgid = pagesNow.Count == 0 ? Model.NewId("page_") : _app.Layout.GetDefaultPageId(pidNow);
            if (pagesNow.Count == 0)
            {
                pagesNow.Add(new PageDef { Id = pgid, Name = Loc.T("Main") });
                _app.Layout.SetDefaultPageId(pidNow, pgid);
            }
            _app.CardsPageId = pgid;
        }
        var cards = _app.Layout.CardsOf(pidNow);
        double cx = Math.Clamp(Math.Round(_app.Layout.Width * 0.05), 0, Math.Max(0, _app.Layout.Width - cw));
        double top = _app.Layout.TopBarHeight + 24.0;
        double bottom = top;
        foreach (CardSpec c in cards)
        {
            if (c.HasRect && (string.IsNullOrEmpty(pgid) || string.IsNullOrEmpty(c.PageId) || c.PageId == pgid))
                bottom = Math.Max(bottom, c.Y + c.H + 16.0);
        }
        double cy = cards.Count == 0 ? top : bottom;
        if (cards.Count > 0 && cy + chh > _app.Layout.Height)
        {
            int overlaps = 0;
            foreach (CardSpec c in cards)
            {
                if (c.HasRect && (string.IsNullOrEmpty(pgid) || string.IsNullOrEmpty(c.PageId) || c.PageId == pgid)
                    && cx < c.X + c.W + 16 && cx + cw + 16 > c.X && top < c.Y + c.H + 16 && top + chh + 16 > c.Y) overlaps++;
            }
            double shift = Math.Min(overlaps, 8) * 24.0;
            cx = Math.Clamp(cx + shift, 0, Math.Max(0, _app.Layout.Width - cw));
            cy = Math.Clamp(top + shift, 0, Math.Max(0, _app.Layout.Height - chh));
        }
        CardSpec card = CardSpec.NewAdded(pgid);
        card.Title = title;
        card.SetRect(cx, cy, cw, chh);
        cards.Add(card);
        return card;
    }

    // ── Game profiles ────────────────────────────────────────────────────────

    private string ProfileRowText(Profile pr)
    {
        string match = string.IsNullOrEmpty(pr.Match) ? Loc.T("no executable") : pr.Match;
        return $"{DashCanvas.CleanText(pr.Name)}  ·  {pr.Cards.Count} {Loc.T("cards")}  ·  {Loc.T("exe: ")}{match}";
    }

    private void RefreshProfileRows()
    {
        Pal p = P;
        string selId = _app.EditPid ?? "";
        foreach (var (id, lbl, btn) in _profileRows)
        {
            if (lbl == null || lbl.IsDisposed) continue;
            Profile pr = _app.Layout.Profiles.FirstOrDefault(x => x.Id == id);
            if (pr == null) continue;
            bool active = selId.Length > 0 && id == selId;
            lbl.Text = ProfileRowText(pr);
            lbl.ForeColor = active ? p.Accent : p.Text;
            lbl.Font = F(12.5f, active);
            if (btn != null && !btn.IsDisposed)
            {
                btn.Kind = active ? "tonal" : "secondary";
                btn.Text = Loc.T(active ? "Selected" : "Select");
            }
        }
    }

    private void RefreshProfileRowText(string profileId)
    {
        Profile pr = _app.Layout.Profiles.FirstOrDefault(x => x.Id == profileId);
        if (pr == null) return;
        foreach (var (id, lbl, _) in _profileRows)
        {
            if (id == profileId && lbl != null && !lbl.IsDisposed) lbl.Text = ProfileRowText(pr);
        }
    }

    private void SelectProfile(string profileId)
    {
        if (_app.EditPid == profileId) return;
        _app.EditPid = profileId;
        _app.CardsPageId = "";
        if (_app.PreviewPid != "auto") _app.PreviewPid = profileId;
        ApplyPaletteInPlace();
        RefreshProfileRows();
        RefreshProfilesTail();
    }

    private void RefreshProfilesTail()
    {
        if (_app.SettingsTab != 3 || !_profilesTailBuilt) return;
        bool redraw = _content.IsHandleCreated && _content.Visible;
        int keepScroll = Math.Max(0, -_content.AutoScrollPosition.Y);
        bool wasInPlace = _inPlaceUpdate;
        _inPlaceUpdate = true;
        _content.SuspendLayout();
        try
        {
            if (redraw) SendMessage(_content.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            foreach (Control c in _profilesTailPanels.ToList())
            {
                _content.Controls.Remove(c);
                c.Dispose();
            }
            _profilesTailPanels.Clear();
            _lblSelectedProfileTitle = null;
            int y = _profilesTailY;
            BuildProfilesTail(ref y);
        }
        finally
        {
            _content.ResumeLayout(true);
            if (keepScroll > 0) _content.AutoScrollPosition = new Point(0, keepScroll);
            if (redraw && _content.IsHandleCreated)
            {
                SendMessage(_content.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                _content.Invalidate(true);
                _content.Update();
            }
            _inPlaceUpdate = wasInPlace;
        }
    }

    private void BuildProfilesTail(ref int y)
    {
        Pal p = P;
        if (Pid.HasValue)
        {
            Profile pr = _app.Layout.Profiles[Pid.Value];
            string profileId = pr.Id;
            Sec s = NewSection(Loc.T("Selected profile: ") + DashCanvas.CleanText(pr.Name), null, y);
            _lblSelectedProfileTitle = s.Title;
            _profilesTailPanels.Add(s.Panel);
            var tbName = MkText(pr.Name, 280, "Profile name");
            tbName.TextChanged += (_, _) =>
            {
                if (_loading) return;
                string v = tbName.Text.Trim();
                if (v.Length > 0)
                {
                    pr.Name = v;
                    _app.MarkEdited();
                    RefreshProfileRowText(profileId);
                    if (_lblSelectedProfileTitle != null) _lblSelectedProfileTitle.Text = Loc.T("Selected profile: ") + DashCanvas.CleanText(pr.Name);
                }
            };
            AddRow(s, "Name", tbName);
            var tbMatch = MkText(pr.Match, 280, "game.exe, game name");
            tbMatch.TextChanged += (_, _) =>
            {
                if (_loading) return;
                pr.Match = tbMatch.Text.Trim();
                _app.MarkEdited();
                RefreshProfileRowText(profileId);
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
                RefreshProfileRowText(profileId);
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
                    RefreshProfileRowText(profileId);
                    if (!appItems.Contains(pr.Match, StringComparer.OrdinalIgnoreCase)) appItems.Add(pr.Match);
                    bool was = _loading;
                    _loading = true;
                    try { cbApp.SetItems(appItems.ToArray(), appItems.Count - 1); } finally { _loading = was; }
                }, "secondary"),
                MkBtn("Refresh running apps", () => { _needGamesRebuild = true; _app.RequestGames(); RefreshGames(); }, "tonal"));
            AddPara(s, "The profile opens automatically when the running fullscreen process matches this executable or name (comma separated values are allowed). RTSS reports the fullscreen app.", p.Muted, 11f);
            AddFlow(s,
                MkBtn("Copy main look", () => { _app.Layout.CopyLookTo(pr); _app.MarkEdited(); ApplyPaletteInPlace(); }, "tonal"),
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
            _profilesTailPanels.Add(s.Panel);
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
    }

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
                    var row = new Panel { Width = s.Width, Height = 42, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
                    bool active = sel != null && sel.Id == pr.Id;
                    var l = new Label
                    {
                        Text = ProfileRowText(pr),
                        AutoSize = false, Width = s.Width - 250, Height = 34, Location = new Point(0, 3), TextAlign = ContentAlignment.MiddleLeft,
                        ForeColor = active ? p.Accent : p.Text, BackColor = p.Card, Font = F(12.5f, active), AutoEllipsis = true,
                    };
                    var bSel = MkBtn(active ? "Selected" : "Select", () => SelectProfile(pidStr), active ? "tonal" : "secondary", 86);
                    bSel.Location = new Point(s.Width - 236, 4);
                    var bCards = MkBtn("Edit cards", () => { _app.EditPid = pidStr; _app.CardsPageId = ""; _app.ShowSettings(2); }, "secondary", 130);
                    bCards.Location = new Point(s.Width - 146, 4);
                    row.Controls.Add(l); row.Controls.Add(bSel); row.Controls.Add(bCards);
                    s.Stack.Controls.Add(row);
                    _profileRows.Add((pidStr, l, bSel));
                }
            }
            FinishSection(s, ref y);
        }
        _profilesTailY = y;
        _profilesTailBuilt = true;
        BuildProfilesTail(ref y);
        RefreshGames();
    }

    // ── Import / Export ──────────────────────────────────────────────────────

    private static string SnapshotLabel(LayoutSnapshotInfo snap)
    {
        string source;
        switch ((snap.Source ?? "").ToLowerInvariant())
        {
            case "tablet": source = Loc.T("Before tablet sync"); break;
            case "restore": source = Loc.T("Before restore"); break;
            case "import": source = Loc.T("Before import"); break;
            case "editor": source = Loc.T("Before editor sync"); break;
            default: source = Loc.T("Before sync"); break;
        }
        string when;
        try { when = DateTimeOffset.FromUnixTimeMilliseconds(snap.Time).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"); }
        catch { when = ""; }
        return source + " · " + when;
    }

    private void RestoreSnapshot(string id)
    {
        if (!_app.RestoreLayoutSnapshot(id, out string err))
        {
            MessageBox.Show(FindForm(), Loc.T("Snapshot restore failed: ") + err, "Hardware Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Rebuild();
    }

    private void BuildImportExport(ref int y)
    {
        Pal p = P;
        {
            Sec s = NewSection("Full backup", "Save or restore everything in one ZIP file: the dashboard layout, wallpaper, hidden sensors, tablet layout, device info and LAN access key. Use this to protect your setup or move it to another PC.", y);
            AddFlow(s,
                MkBtn("Back up everything…", () =>
                {
                    using var dlg = new SaveFileDialog { Title = Loc.T("Save full backup"), Filter = Loc.T("Backup files|*.hmbackup.zip;*.zip|All files|*.*"), FileName = "hardware-monitor-backup-" + DateTime.Now.ToString("yyyyMMdd") + ".hmbackup.zip" };
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                    try
                    {
                        _app.SaveCacheNow();
                        int n = BackupManager.CreateBackup(dlg.FileName, _app.DataDir, _app.BridgeDir);
                        Diagnostics.Write("Backup created: " + n + " files -> " + dlg.FileName);
                        _app.Toast(string.Format(Loc.T("Backup saved ({0} files)"), n));
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(FindForm(), Loc.T("Backup failed: ") + ex.Message, "Hardware Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }, "primary"),
                MkBtn("Restore everything…", () =>
                {
                    using var dlg = new OpenFileDialog { Title = Loc.T("Choose a full backup"), Filter = Loc.T("Backup files|*.hmbackup.zip;*.zip|All files|*.*") };
                    if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                    if (MessageBox.Show(FindForm(), Loc.T("Restore this backup?\n\nIt replaces the layout, wallpaper and bridge data on this PC."), Loc.T("Restore full backup"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                    try
                    {
                        int n = BackupManager.RestoreBackup(dlg.FileName, _app.DataDir, _app.BridgeDir);
                        _app.ReloadAfterRestore();
                        Diagnostics.Write("Backup restored: " + n + " files <- " + dlg.FileName);
                        _app.Toast(string.Format(Loc.T("Backup restored ({0} files)"), n));
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(FindForm(), Loc.T("Restore failed: ") + ex.Message, "Hardware Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }, "tonal"));
            FinishSection(s, ref y);
        }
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
            var snapshots = _app.Bridge?.ListLayoutSnapshots() ?? new List<LayoutSnapshotInfo>();
            Sec s = NewSection("Layout snapshots", "The built-in bridge keeps the last 10 layouts from before an editor sync, a tablet sync or a restore. Click Restore to put one back on this PC and send it to the tablet.", y);
            if (_app.Bridge == null)
            {
                AddBullet(s, "The built-in bridge is not running on this PC.", p.Muted);
            }
            else if (snapshots.Count == 0)
            {
                AddBullet(s, "No layout snapshots yet.", p.Muted);
            }
            else
            {
                foreach (LayoutSnapshotInfo snap in snapshots)
                {
                    string id = snap.Id;
                    Label lbl = MkLabel(SnapshotLabel(snap), p.Text, 13f);
                    lbl.Margin = new Padding(0, 8, 12, 3);
                    AddFlow(s, lbl, MkBtn("Restore", () => RestoreSnapshot(id), "tonal"));
                }
            }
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
