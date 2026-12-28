// Card editor: edit a card's grid, charts, sensors, colors and thresholds with a live preview.

namespace HardwareMonitor;

public sealed class CardEditorView : UserControl, IWheelScrollable
{
    private readonly MainForm _app;
    private readonly Panel _header;
    private readonly Panel _body;
    private readonly Panel _scroll;
    private readonly Panel _content;
    private readonly UiScrollBar _vbar;
    private readonly Panel _previewPanel;
    private readonly CardPreviewControl _preview;
    private readonly Label _subtitle;
    private readonly Label _previewHint;

    public string CardId = "";
    private string _profileId = "";
    private int _selChart = -1;
    private int _selSensor = -1;
    private bool _loading;
    private bool _inRebuild;
    private int _lastWidth = -1;
    private int _lastTickSec = -1;
    private int _lastCatalogCount = -1;
    private int _scrollY;

    public CardEditorView(MainForm app)
    {
        _app = app;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);

        _header = new Panel { Dock = DockStyle.Top, Height = 62 };
        _header.Paint += (s, e) =>
        {
            Graphics g = e.Graphics;
            Pal p = P;
            using var b = new SolidBrush(p.Bg); g.FillRectangle(b, _header.ClientRectangle);
            using var ln = new Pen(Theme.Mix(p.Card, p.Text, 0.09f), 1);
            g.DrawLine(ln, 0, _header.Height - 1, _header.Width, _header.Height - 1);
        };
        _subtitle = new Label
        {
            AutoSize = false, Location = new Point(110, 34), Height = 20, ForeColor = P.Muted,
            BackColor = Color.Transparent, Font = UiFonts.Get(12f), AutoEllipsis = true,
        };
        _header.Controls.Add(_subtitle);
        Controls.Add(_header);

        _body = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), Padding = new Padding(0) };
        _scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = false, Margin = new Padding(0) };
        _content = new Panel { Location = new Point(0, 0), Margin = new Padding(0) };
        _scroll.Controls.Add(_content);
        _vbar = new UiScrollBar(P) { Dock = DockStyle.Right, Width = 14 };
        _vbar.ValueChanged += (_, _) => { _scrollY = _vbar.Value; _content.Top = -_scrollY; };
        _previewPanel = new Panel { Dock = DockStyle.Right, Width = 400, Padding = new Padding(12), Margin = new Padding(0) };
        _body.Resize += (_, _) =>
        {
            _previewPanel.Width = Math.Max(260, (int)(_body.ClientSize.Width * 0.34f));
            LayoutScroll();
        };
        _preview = new CardPreviewControl { Dock = DockStyle.Fill };
        _previewHint = new Label
        {
            Dock = DockStyle.Bottom, Height = 34, TextAlign = ContentAlignment.MiddleCenter, ForeColor = P.Muted,
            BackColor = Color.Transparent, Font = UiFonts.Get(11f),
            Text = Loc.T("Live preview · standalone card"),
        };
        _previewPanel.Controls.Add(_preview);
        _previewPanel.Controls.Add(_previewHint);
        _body.Controls.Add(_scroll);
        _body.Controls.Add(_vbar);
        _body.Controls.Add(_previewPanel);
        Controls.Add(_body);
        _body.BringToFront();

        _scroll.Resize += (_, _) =>
        {
            if (_inRebuild || !IsHandleCreated || !Visible) return;
            int w = TargetWidth();
            if (Math.Abs(w - _lastWidth) > 8) Rebuild();
            else LayoutScroll();
        };
    }

    private void LayoutScroll()
    {
        if (_content == null || _scroll == null || _vbar == null) return;
        _content.Width = Math.Max(100, _scroll.ClientSize.Width);
        _content.Height = Math.Max(10, _y + 8);
        _vbar.Configure(_content.Height, _scroll.ClientSize.Height);
        _scrollY = Math.Clamp(_scrollY, 0, _vbar.MaxValue);
        _content.Top = -_scrollY;
        _vbar.Value = _scrollY;
    }

    private void ScrollBy(int dy)
    {
        if (_vbar == null) return;
        _scrollY = Math.Clamp(_scrollY + dy, 0, _vbar.MaxValue);
        _content.Top = -_scrollY;
        _vbar.Value = _scrollY;
    }

    public bool HandleWheel(int delta)
    {
        if (!Visible || _scroll == null || _vbar == null || _vbar.MaxValue <= 0 || delta == 0) return false;
        Point pos = Cursor.Position;
        Rectangle sr = _scroll.RectangleToScreen(_scroll.ClientRectangle);
        Rectangle vr = _vbar.RectangleToScreen(_vbar.ClientRectangle);
        if (!sr.Contains(pos) && !vr.Contains(pos)) return false;
        ScrollBy(-Math.Sign(delta) * Math.Max(64, _scroll.ClientSize.Height / 5));
        return true;
    }

    private Pal P => Theme.BuildPalette(_app.Layout, string.IsNullOrEmpty(_profileId) ? null : _app.Layout.ProfileIndex(_profileId), _app.MaterialDark);
    private int? Pid => string.IsNullOrEmpty(_profileId) ? null : _app.Layout.ProfileIndex(_profileId);

    public CardSpec FindCard()
    {
        List<CardSpec> cards = _app.Layout.CardsOf(Pid);
        return cards.FirstOrDefault(c => c.Id == CardId);
    }

    private int TargetWidth() => Math.Max(420, _scroll.ClientSize.Width - 40);

    public void Open(string cardId, string profileId, bool keepState = false)
    {
        string nextCard = cardId ?? "";
        string nextProfile = profileId ?? "";
        bool same = nextCard == CardId && nextProfile == _profileId;
        CardId = nextCard;
        _profileId = nextProfile;
        if (!keepState || !same)
        {
            _selChart = -1;
            _selSensor = -1;
            _scrollY = 0;
        }
        _lastWidth = -1;
        Rebuild();
    }

    public void SyncLive()
    {
        _preview.Layout = _app.Layout;
        _preview.Sensors = _app.Sensors;
        _preview.Data = _app.Data;
        _preview.CardId = CardId;
        _preview.ProfileId = _profileId;
        _preview.Wallpaper = _app.Wallpaper;
        _preview.Invalidate();
        UpdateSubtitle();
    }

    public void TickLive()
    {
        int sec = DateTime.Now.Second;
        if (sec != _lastTickSec)
        {
            _lastTickSec = sec;
            if (_app.Sensors.Catalog.Count != _lastCatalogCount && _app.Sensors.Catalog.Count > 0 && !_inRebuild) Rebuild();
            SyncLive();
        }
    }

    private void UpdateSubtitle()
    {
        CardSpec card = FindCard();
        if (card == null)
        {
            _subtitle.Text = Loc.T("Card not found");
            return;
        }
        string pageName = _app.Layout.FindPageName(Pid, card.PageId);
        CardRect r = ResolveCardRect(card);
        string dims = $"X {r.X:0} Y {r.Y:0}  ·  {r.W:0}×{r.H:0}";
        _subtitle.Text = $"{DashCanvas.CleanText(card.Title)}  ·  {Loc.T(pageName)}  ·  {dims}";
    }

    // ── small control factories ──────────────────────────────────────────────

    private static Color Mix(Color a, Color b, float t) => Theme.Mix(a, b, t);

    private Label MkLabel(string text, Color color, float px = 12.5f, bool bold = false, int maxWidth = 0)
    {
        var l = new Label
        {
            Text = Loc.T(text), AutoSize = true, ForeColor = color, BackColor = Color.Transparent,
            Font = UiFonts.Get(px, bold),
            Margin = new Padding(0, 3, 0, 3),
        };
        if (maxWidth > 0) l.MaximumSize = new Size(maxWidth, 0);
        return l;
    }

    private UiButton MkBtn(string text, Action click, string kind = "secondary", int width = 0)
    {
        Pal p = P;
        string label = Loc.T(text);
        var b = new UiButton(label, p, kind) { Height = 32, Margin = new Padding(0, 3, 6, 3) };
        b.Width = width > 0 ? width : UiButton.Measure(label, b.Font);
        b.Click += (_, _) => { try { click(); } catch { } };
        return b;
    }

    private InputBox MkText(string value, int width = 260, string placeholder = "")
    {
        return new InputBox(value, P, width, Loc.T(placeholder)) { Margin = new Padding(0, 3, 0, 3) };
    }

    private Dropdown MkCombo(string[] items, int selected, Action<int> changed, int width = 240)
    {
        var cb = new Dropdown(items.Select(Loc.T).ToArray(), selected, P, width);
        cb.SelectedIndexChanged += (_, _) => { if (!_loading) changed(cb.SelectedIndex); };
        return cb;
    }

    private NumberBox MkNum(decimal val, decimal min, decimal max, decimal step, Action<decimal> changed, int width = 90)
    {
        var n = new NumberBox(val, min, max, step, P, width);
        n.ValueChanged += (_, _) => { if (!_loading) changed(n.Value); };
        return n;
    }

    private Toggle MkCheck(string text, bool val, Action<bool> changed)
    {
        var c = new Toggle(Loc.T(text), val, P) { Margin = new Padding(0, 3, 10, 3) };
        c.CheckedChanged += (_, _) => { if (!_loading) changed(c.Checked); };
        return c;
    }

    private ColorChip MkColorBtn(string hex, Action<string> changed)
    {
        return new ColorChip(hex, P, hx => { if (!_loading) changed(hx); }) { Margin = new Padding(0, 3, 6, 3) };
    }

    private sealed class Sec
    {
        public Panel Panel;
        public TableLayoutPanel Stack;
        public int Width;
        public Pal P;
    }

    private int _y;

    private Sec NewSection(string title, string desc)
    {
        Pal p = P;
        int w = TargetWidth();
        var panel = new Panel { BackColor = p.Card, Location = new Point(16, _y), Width = w };
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Location = new Point(16, 14), BackColor = p.Card, Margin = new Padding(0), Padding = new Padding(0),
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, w - 32));
        var s = new Sec { Panel = panel, Stack = stack, Width = w - 32, P = p };
        var lt = MkLabel(title, p.Text, 15f, true);
        lt.Margin = new Padding(0, 0, 0, 2);
        stack.Controls.Add(lt);
        if (!string.IsNullOrEmpty(desc))
        {
            var ld = MkLabel(desc, p.Muted, 11.5f, false, w - 36);
            ld.Margin = new Padding(0, 0, 0, 8);
            stack.Controls.Add(ld);
        }
        panel.Controls.Add(stack);
        _content.Controls.Add(panel);
        return s;
    }

    private void FinishSection(Sec s)
    {
        int prefH = s.Stack.GetPreferredSize(new Size(s.Width, 0)).Height;
        s.Stack.Size = new Size(s.Width, prefH);
        s.Panel.Height = prefH + 30;
        _y += s.Panel.Height + 12;
        _content.Height = _y + 8;
        if (!_inRebuild) LayoutScroll();
    }

    private void AddRow(Sec s, string label, Control c, int labelW = 190)
    {
        Pal p = s.P;
        int h = Math.Max(34, c.Height + 6);
        var row = new Panel { Width = s.Width, Height = h, Margin = new Padding(0, 2, 0, 2), BackColor = p.Card };
        string labelText = Loc.T(label);
        Font lf = UiFonts.Get(12.5f);
        int need = TextRenderer.MeasureText(labelText, lf).Width + 16;
        int lw = Math.Min(Math.Max(labelW, need), Math.Max(labelW, s.Width - 110));
        var l = new Label
        {
            Text = labelText, AutoSize = false, Width = lw, Height = 32, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
            ForeColor = p.Text, BackColor = p.Card, Font = lf, Location = new Point(0, (h - 32) / 2),
        };
        c.Location = new Point(lw, Math.Max(0, (h - c.Height) / 2));
        c.Width = Math.Min(c.Width, Math.Max(100, s.Width - lw - 6));
        row.Controls.Add(l); row.Controls.Add(c);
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

    private void AddPara(Sec s, string text, Color color, float px = 11.5f)
    {
        var l = MkLabel(text, color, px, false, s.Width - 8);
        l.Margin = new Padding(0, 2, 0, 2);
        s.Stack.Controls.Add(l);
    }

    private Control FieldBox(string label, Control c)
    {
        string text = Loc.T(label);
        Font lf = UiFonts.Get(11f, true);
        int tw = TextRenderer.MeasureText(text, lf, new Size(2000, 20), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + 8;
        int pw = Math.Max(c.Width + 8, tw + 8);
        var p = new Panel { Width = pw, Height = 56, Margin = new Padding(0, 0, 14, 0), BackColor = P.Card };
        var l = new Label { Text = text, AutoSize = false, Width = pw, Height = 20, ForeColor = P.Muted, BackColor = P.Card, Font = lf, Location = new Point(0, 0), AutoEllipsis = true };
        c.Location = new Point(0, 22);
        p.Controls.Add(l); p.Controls.Add(c);
        return p;
    }

    // ── Build ────────────────────────────────────────────────────────────────

    public void Rebuild()
    {
        if (_inRebuild) return;
        CardSpec card = FindCard();
        _inRebuild = true;
        try
        {
            _loading = true;
            _lastWidth = TargetWidth();
            _lastCatalogCount = _app.Sensors.Catalog.Count;
            _y = 14;
            _content.Top = 0;
            _content.SuspendLayout();
            foreach (Control c in _content.Controls.Cast<Control>().ToList()) c.Dispose();
            _content.Controls.Clear();
            Pal p = P;
            BackColor = p.Bg;
            _body.BackColor = p.Bg;
            _scroll.BackColor = p.Bg;
            _content.BackColor = p.Bg;
            _header.BackColor = p.Bg;
            _previewPanel.BackColor = p.Bg;
            _previewHint.ForeColor = p.Muted;
            _vbar.SetPal(p);

            // Header controls (recreate each rebuild to refresh colors)
            foreach (Control c in _header.Controls.Cast<Control>().ToList()) if (c != _subtitle) c.Dispose();
            var btnBack = MkBtn("‹ Back", () => _app.BackFromEditor(), "secondary", 84);
            btnBack.Location = new Point(16, 14);
            _header.Controls.Add(btnBack);
            var lblTitle = new Label
            {
                Text = Loc.T("Card Editor"), AutoSize = true, Location = new Point(110, 10), ForeColor = p.Text,
                BackColor = p.Bg, Font = UiFonts.Get(17f, true),
            };
            _header.Controls.Add(lblTitle);
            _subtitle.Location = new Point(111, 35);
            _subtitle.Width = Math.Max(100, _header.Width - 130);
            _subtitle.ForeColor = p.Muted;
            _subtitle.BackColor = p.Bg;
            _header.Invalidate();

            if (card == null)
            {
                var s = NewSection("Card not found", "The card was removed or the layout changed. Go back and pick another card.");
                FinishSection(s);
                LayoutScroll();
                return;
            }
            if (_selChart < 0 || _selChart >= card.Charts.Count) _selChart = card.Charts.Count > 0 ? 0 : -1;
            if (_selSensor < 0 || _selSensor >= card.Sensors.Count) _selSensor = card.Sensors.Count > 0 ? 0 : -1;

            BuildCardSection(card);
            BuildChartsSection(card);
            BuildSensorsSection(card);
            _content.ResumeLayout(true);
            LayoutScroll();
            SyncLive();
        }
        finally { _loading = false; _inRebuild = false; }
    }

    private List<CardSpec> PageCards(string pageId)
    {
        List<CardSpec> all = _app.Layout.CardsOf(Pid);
        var pageCards = new List<CardSpec>();
        foreach (int i in _app.Layout.CardsForPage(Pid, pageId))
            if (i >= 0 && i < all.Count) pageCards.Add(all[i]);
        return pageCards;
    }

    /// <summary>Position and size shown in the editor. Legacy grid cards show their current grid rect.</summary>
    private CardRect ResolveCardRect(CardSpec card)
    {
        if (card == null) return new CardRect(0, 0, 160, 100);
        if (card.HasRect) return new CardRect((float)card.X, (float)card.Y, (float)card.W, (float)card.H);
        List<CardSpec> pageCards = PageCards(card.PageId);
        int idx = pageCards.IndexOf(card);
        if (idx >= 0)
        {
            float vw = Math.Max(_app.Layout.Width, 640), vh = Math.Max(_app.Layout.Height, 400);
            float topBar = _app.Layout.TopBarHeight;
            float pageBar = _app.Layout.PagesOf(Pid).Count > 1 ? 42f : 0f;
            List<CardRect> rects = CardGrid.PlaceRects(pageCards, vw, vh, topBar, pageBar);
            if (idx < rects.Count) return rects[idx];
        }
        return new CardRect(0, 0, 160, 100);
    }

    // Turns the page's legacy grid positions into pixel rects only when the user changes a position or size.
    private void MaterializeForEdit(CardSpec card)
    {
        if (card == null || card.HasRect) return;
        float vw = Math.Max(_app.Layout.Width, 640), vh = Math.Max(_app.Layout.Height, 400);
        float topBar = _app.Layout.TopBarHeight;
        float pageBar = _app.Layout.PagesOf(Pid).Count > 1 ? 42f : 0f;
        CardGrid.MaterializeRects(PageCards(card.PageId), vw, vh, topBar, pageBar);
    }

    private void BuildCardSection(CardSpec card)
    {
        Pal p = P;
        CardRect rect = ResolveCardRect(card);
        Sec s = NewSection("Card", "Cards sit at free pixel positions on the dashboard canvas. Drag cards on the dashboard to move and resize them, or set the position and size here.");
        var tbTitle = MkText(card.Title, 280, "Card title");
        tbTitle.TextChanged += (_, _) => { if (_loading) return; card.Title = tbTitle.Text; _app.MarkEdited(); UpdateSubtitle(); };
        AddRow(s, "Title", tbTitle);

        var pages = _app.Layout.PagesOf(Pid);
        var pageNames = pages.Select(pg => pg.Name).ToArray();
        int pageIdx = pages.FindIndex(pg => pg.Id == card.PageId);
        if (pageNames.Length > 0)
        {
            var cbPage = MkCombo(pageNames, pageIdx < 0 ? 0 : pageIdx, i => { card.PageId = pages[i].Id; _app.MarkEdited(); Rebuild(); }, 240);
            AddRow(s, "Page", cbPage);
        }
        var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
        int maxW = Math.Max(640, _app.Layout.Width), maxH = Math.Max(400, _app.Layout.Height);
        void CommitCard() { Model.ClampCard(card, _app.Layout.Width, _app.Layout.Height); _app.MarkEdited(); UpdateSubtitle(); }
        fl.Controls.Add(FieldBox("X (pixels)", MkNum((decimal)Math.Round(rect.X), 0, maxW, 10, v => { MaterializeForEdit(card); card.X = (double)v; CommitCard(); })));
        fl.Controls.Add(FieldBox("Y (pixels)", MkNum((decimal)Math.Round(rect.Y), 0, maxH, 10, v => { MaterializeForEdit(card); card.Y = (double)v; CommitCard(); })));
        fl.Controls.Add(FieldBox("Width (pixels)", MkNum((decimal)Math.Round(rect.W), 160, maxW, 10, v => { MaterializeForEdit(card); card.W = (double)v; CommitCard(); })));
        fl.Controls.Add(FieldBox("Height (pixels)", MkNum((decimal)Math.Round(rect.H), 100, maxH, 10, v => { MaterializeForEdit(card); card.H = (double)v; CommitCard(); })));
        fl.Controls.Add(FieldBox("Sensor columns (auto layout)", MkNum(card.SensorColumns, 1, 16, 1, v => { card.SensorColumns = (int)v; _app.MarkEdited(); })));
        int li = Array.IndexOf(Model.LAYOUTS, card.ChartLayout); if (li < 0) li = 0;
        fl.Controls.Add(FieldBox("Chart layout (auto layout)", MkCombo(Model.LAYOUT_LABELS, li, i => { card.ChartLayout = Model.LAYOUTS[i]; _app.MarkEdited(); }, 150)));
        s.Stack.Controls.Add(fl);
        var tbRefresh = MkText(card.RefreshMs.HasValue ? card.RefreshMs.Value.ToString() : "", 110, "default");
        tbRefresh.TextChanged += (_, _) =>
        {
            if (_loading) return;
            string t = tbRefresh.Text.Trim();
            if (t.Length == 0) { card.RefreshMs = null; _app.MarkEdited(); return; }
            if (int.TryParse(t, out int ms)) { card.RefreshMs = Math.Clamp(ms, 250, 60000); _app.MarkEdited(); }
        };
        AddRow(s, "Card refresh (ms, blank = default)", tbRefresh);
        FinishSection(s);
    }

    private void AddBlockRow(Sec s, bool hasBlock, double x, double y, double w, double h, Action<double, double, double, double> set, Action clear)
    {
        var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = s.P.Card, Margin = new Padding(0, 2, 0, 2) };
        static string Fmt(double v) => (v * 100.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        InputBox tx = MkText(hasBlock ? Fmt(x) : "", 90, "Auto");
        InputBox ty = MkText(hasBlock ? Fmt(y) : "", 90, "Auto");
        InputBox tw = MkText(hasBlock ? Fmt(w) : "", 90, "Auto");
        InputBox th = MkText(hasBlock ? Fmt(h) : "", 90, "Auto");
        void Parse()
        {
            if (_loading) return;
            string sx = tx.Text.Trim().Replace(',', '.'), sy = ty.Text.Trim().Replace(',', '.');
            string sw = tw.Text.Trim().Replace(',', '.'), sh = th.Text.Trim().Replace(',', '.');
            if (sx.Length == 0 || sy.Length == 0 || sw.Length == 0 || sh.Length == 0)
            {
                clear();
                _app.MarkEdited();
                return;
            }
            if (double.TryParse(sx, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double vx) &&
                double.TryParse(sy, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double vy) &&
                double.TryParse(sw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double vw) &&
                double.TryParse(sh, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double vh))
            {
                double fx = Math.Clamp(vx / 100.0, 0, 1), fy = Math.Clamp(vy / 100.0, 0, 1);
                double fw = Math.Clamp(vw / 100.0, 0.06, 1), fh = Math.Clamp(vh / 100.0, 0.06, 1);
                Model.ClampBlockValues(ref fx, ref fy, ref fw, ref fh);
                set(fx, fy, fw, fh);
                _app.MarkEdited();
            }
        }
        tx.TextChanged += (_, _) => Parse();
        ty.TextChanged += (_, _) => Parse();
        tw.TextChanged += (_, _) => Parse();
        th.TextChanged += (_, _) => Parse();
        fl.Controls.Add(FieldBox("Block X % (blank = auto)", tx));
        fl.Controls.Add(FieldBox("Block Y %", ty));
        fl.Controls.Add(FieldBox("Block width %", tw));
        fl.Controls.Add(FieldBox("Block height %", th));
        fl.Controls.Add(MkBtn("Auto block", () => { clear(); _app.MarkEdited(); Rebuild(); }, "secondary"));
        s.Stack.Controls.Add(fl);
    }

    private List<(string id, string label)> SensorChoices()
    {
        var list = _app.Sensors.Catalog
            .GroupBy(x => x.Id).Select(g => g.First())
            .OrderBy(x => x.Group, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x =>
            {
                string name = (x.Name ?? "").Trim();
                string group = (x.Group ?? "").Trim();
                string unit = (x.Unit ?? "").Trim();
                string label = name.Length > 0 ? name : group;
                if (unit.Length > 0) label += $" ({unit})";
                if (group.Length > 0 && name.Length > 0) label += $" · {group}";
                return (x.Id, label);
            })
            .ToList();
        return list;
    }

    private Dropdown SensorCombo(string currentId, Action<string> changed, int width = 300, string noneLabel = "— No sensor —")
    {
        var opts = SensorChoices();
        var labels = new List<string> { Loc.T(noneLabel) };
        var ids = new List<string> { "" };
        labels.AddRange(opts.Select(o => o.label));
        ids.AddRange(opts.Select(o => o.id));
        int sel = ids.IndexOf(currentId ?? "");
        if (sel < 0 && !string.IsNullOrEmpty(currentId))
        {
            labels.Insert(1, Loc.T("Missing: ") + currentId);
            ids.Insert(1, currentId);
            sel = 1;
        }
        if (sel < 0) sel = 0;
        var cb = new Dropdown(labels.ToArray(), sel, P, width)
        {
            Searchable = true,
            PopupMinWidth = 620,
            SearchPlaceholder = Loc.T("Search sensors…"),
        };
        cb.SelectedIndexChanged += (_, _) => { if (!_loading) changed(ids[cb.SelectedIndex]); };
        return cb;
    }

    private void BuildChartsSection(CardSpec card)
    {
        Pal p = P;
        // Chart list
        {
            Sec s = NewSection("Charts", "Charts show history lines, gauges or bars. A chart can also own sensor rows below it via the sensor's chart link.");
            for (int i = 0; i < card.Charts.Count; i++)
            {
                ChartSpec ch = card.Charts[i];
                int captured = i;
                bool active = i == _selChart;
                var row = new Panel { Width = s.Width, Height = 38, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
                var l = new Label
                {
                    Text = $"{i + 1}. {DashCanvas.CleanText(string.IsNullOrEmpty(ch.Title) ? Loc.T("Chart") : ch.Title)}  ·  {Loc.T(ch.DisplayType)}",
                    AutoSize = false, Width = s.Width - 110, Height = 32, Location = new Point(0, 3), TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = active ? p.Accent : p.Text, BackColor = p.Card, Font = UiFonts.Get(12.5f, active), AutoEllipsis = true,
                };
                var bSel = MkBtn(active ? "Selected" : "Select", () => { _selChart = captured; Rebuild(); }, active ? "tonal" : "secondary", 92);
                bSel.Location = new Point(s.Width - 96, 3);
                row.Controls.Add(l); row.Controls.Add(bSel);
                s.Stack.Controls.Add(row);
            }
            if (card.Charts.Count == 0) AddPara(s, "No charts yet. Add one below.", p.Muted, 12f);
            AddFlow(s,
                MkBtn("+ Add chart", () =>
                {
                    ChartSpec ch = ChartSpec.NewAdded();
                    card.Charts.Add(ch);
                    _selChart = card.Charts.Count - 1;
                    _app.MarkEdited();
                    Rebuild();
                }, "primary"),
                MkBtn("Duplicate", () =>
                {
                    if (_selChart < 0 || _selChart >= card.Charts.Count) return;
                    ChartSpec copy = CloneChart(card.Charts[_selChart]);
                    copy.Id = Model.NewId("c_");
                    copy.Title = (string.IsNullOrEmpty(copy.Title) ? "Chart" : copy.Title) + " copy";
                    if (copy.HasBlock)
                    {
                        copy.SetBlock(copy.BlockX + 0.03, copy.BlockY + 0.03, copy.BlockW, copy.BlockH);
                        Model.ClampBlock(copy);
                    }
                    card.Charts.Insert(_selChart + 1, copy);
                    _selChart++;
                    _app.MarkEdited();
                    Rebuild();
                }, "secondary"),
                MkBtn("Remove", () =>
                {
                    if (_selChart < 0 || _selChart >= card.Charts.Count) return;
                    string id = card.Charts[_selChart].Id;
                    card.Charts.RemoveAt(_selChart);
                    foreach (SensorSpec ss in card.Sensors) if (ss.ChartId == id) ss.ChartId = "";
                    if (_selChart >= card.Charts.Count) _selChart = card.Charts.Count - 1;
                    _app.MarkEdited();
                    Rebuild();
                }, "danger"),
                MkBtn("▲ Up", () =>
                {
                    if (_selChart <= 0) return;
                    (card.Charts[_selChart - 1], card.Charts[_selChart]) = (card.Charts[_selChart], card.Charts[_selChart - 1]);
                    _selChart--;
                    _app.MarkEdited();
                    Rebuild();
                }, "secondary"),
                MkBtn("▼ Down", () =>
                {
                    if (_selChart < 0 || _selChart + 1 >= card.Charts.Count) return;
                    (card.Charts[_selChart + 1], card.Charts[_selChart]) = (card.Charts[_selChart], card.Charts[_selChart + 1]);
                    _selChart++;
                    _app.MarkEdited();
                    Rebuild();
                }, "secondary"));
            FinishSection(s);
        }
        if (_selChart < 0 || _selChart >= card.Charts.Count) return;
        ChartSpec chart = card.Charts[_selChart];
        {
            Sec s = NewSection(Loc.T("Chart settings: ") + DashCanvas.CleanText(string.IsNullOrEmpty(chart.Title) ? Loc.T("Chart") : chart.Title), null);
            var tbTitle = MkText(chart.Title, 280, "Chart title");
            tbTitle.TextChanged += (_, _) => { if (_loading) return; chart.Title = tbTitle.Text; _app.MarkEdited(); };
            AddRow(s, "Title", tbTitle);
            AddRow(s, "Sensor", SensorCombo(chart.SensorId, id => { chart.SensorId = id; _app.MarkEdited(); Rebuild(); }, 320));
            int dti = Array.IndexOf(Model.DISPLAY_TYPES, chart.DisplayType); if (dti < 0) dti = 0;
            AddRow(s, "Display type", MkCombo(Model.DISPLAY_TYPE_LABELS, dti, i => { chart.DisplayType = Model.DISPLAY_TYPES[i]; _app.MarkEdited(); Rebuild(); }, 200));
            string[] procKeys = { "", "none", "cpu", "ram", "gpu", "vram" };
            string[] procLabels = { Loc.T("Auto (from title or sensor)"), Loc.T("Off"), "CPU", Loc.T("Memory (RAM)"), "GPU", Loc.T("Memory (VRAM)") };
            int pi = Array.IndexOf(procKeys, (chart.TopProcesses ?? "").Trim().ToLowerInvariant());
            if (pi < 0) pi = 0;
            AddRow(s, "Top processes", MkCombo(procLabels, pi, i => { chart.TopProcesses = procKeys[i]; _app.MarkEdited(); }, 260));
            AddRow(s, "Top process font size (%)", MkNum(chart.TopProcessFontSize, 50, 200, 10, v => { chart.TopProcessFontSize = (int)v; _app.MarkEdited(); }, 110));
            AddRow(s, "Compare sensor", SensorCombo(chart.SensorId2, id => { chart.SensorId2 = id; _app.MarkEdited(); Rebuild(); }, 320, "— None —"));
            AddRow(s, "Compare color", MkColorBtn(string.IsNullOrEmpty(chart.Color2) ? "#f472b6" : chart.Color2, hx => { chart.Color2 = hx; _app.MarkEdited(); }));
            AddRow(s, "Color", MkColorBtn(chart.Color, hx => { chart.Color = hx; _app.MarkEdited(); }));
            int fi = Array.IndexOf(Model.FONT_SIZES, chart.FontSize); if (fi < 0) fi = 1;
            AddRow(s, "Font size", MkCombo(Model.FONT_LABELS, fi, i => { chart.FontSize = Model.FONT_SIZES[i]; _app.MarkEdited(); }, 160));
            AddRow(s, "Decimals", MkNum(chart.Decimals, 0, 4, 1, v => { chart.Decimals = (int)v; _app.MarkEdited(); }));
            int ci = Array.IndexOf(Model.CONVERTS, chart.Convert); if (ci < 0) ci = 0;
            AddRow(s, "Convert", MkCombo(Model.CONVERT_LABELS, ci, i => { chart.Convert = Model.CONVERTS[i]; _app.MarkEdited(); Rebuild(); }, 220));
            AddRow(s, "Line width (1–8)", MkNum(chart.LineWidth, 1, 8, 1, v => { chart.LineWidth = (int)v; _app.MarkEdited(); }));
            AddFlow(s, MkCheck("Fill area under line", chart.Fill, v => { chart.Fill = v; _app.MarkEdited(); }));
            AddPara(s, Model.DropdownPreview(0, "") is string ? "Range: leave empty for automatic scaling (percent sensors scale to 100%)." : "", p.Muted, 11f);
            var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, Width = s.Width, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
            var tbMin = MkText(chart.RangeMin.HasValue ? chart.RangeMin.Value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "", 96, "Auto");
            var tbMax = MkText(chart.RangeMax.HasValue ? chart.RangeMax.Value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "", 96, "Auto");
            void ParseRange(InputBox tb, bool isMin)
            {
                if (_loading) return;
                string t = tb.Text.Trim().Replace(',', '.');
                if (t.Length == 0) { if (isMin) chart.RangeMin = null; else chart.RangeMax = null; _app.MarkEdited(); return; }
                if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dv))
                {
                    if (isMin) chart.RangeMin = dv; else chart.RangeMax = dv;
                    _app.MarkEdited();
                }
            }
            tbMin.TextChanged += (_, _) => ParseRange(tbMin, true);
            tbMax.TextChanged += (_, _) => ParseRange(tbMax, false);
            var tbWarn = MkText(chart.ZoneWarn.HasValue ? chart.ZoneWarn.Value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "", 96, "Off");
            var tbCrit = MkText(chart.ZoneCrit.HasValue ? chart.ZoneCrit.Value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "", 96, "Off");
            void ParseZone(InputBox tb, bool isWarn)
            {
                if (_loading) return;
                string t = tb.Text.Trim().Replace(',', '.');
                if (t.Length == 0) { if (isWarn) chart.ZoneWarn = null; else chart.ZoneCrit = null; _app.MarkEdited(); return; }
                if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dv))
                {
                    if (isWarn) chart.ZoneWarn = dv; else chart.ZoneCrit = dv;
                    _app.MarkEdited();
                }
            }
            tbWarn.TextChanged += (_, _) => ParseZone(tbWarn, true);
            tbCrit.TextChanged += (_, _) => ParseZone(tbCrit, false);
            fl.Controls.Add(FieldBox("Range minimum", tbMin));
            fl.Controls.Add(FieldBox("Range maximum", tbMax));
            fl.Controls.Add(FieldBox("Warning zone", tbWarn));
            fl.Controls.Add(FieldBox("Critical zone", tbCrit));
            int hi = Array.IndexOf(Model.HISTORY_MINUTES, chart.HistoryMinutes); if (hi < 0) hi = 0;
            fl.Controls.Add(FieldBox("History window", MkCombo(Model.HISTORY_LABELS, hi, i => { chart.HistoryMinutes = Model.HISTORY_MINUTES[i]; _app.MarkEdited(); }, 210)));
            s.Stack.Controls.Add(fl);
            AddPara(s, "Compare sensor draws a second line for Multi-line and Stacked area charts. Threshold zones shade the chart above the warning and critical values.", p.Muted, 11f);
            AddBlockRow(s, chart.HasBlock, chart.BlockX, chart.BlockY, chart.BlockW, chart.BlockH,
                (bx, by, bw, bh) => chart.SetBlock(bx, by, bw, bh), chart.ClearBlock);
            FinishSection(s);
        }
        // Dynamic color + thresholds
        {
            Sec s = NewSection("Chart color rules", "Optional: change the chart color above threshold values, or color it from another sensor (for example GPU temperature).");
            if (chart.DynamicColor == null) chart.DynamicColor = new DynamicColor { Enabled = false, BaseColor = chart.Color, Thresholds = new List<Threshold>(), ColorSensorId = "", ColorSensorSource = "hwinfo", ColorSensorConvert = "none" };
            DynamicColor dc = chart.DynamicColor;
            AddFlow(s, MkCheck("Enable dynamic color", dc.Enabled, v => { dc.Enabled = v; _app.MarkEdited(); }));
            AddRow(s, "Base color", MkColorBtn(string.IsNullOrEmpty(dc.BaseColor) ? chart.Color : dc.BaseColor, hx => { dc.BaseColor = hx; _app.MarkEdited(); }));
            AddRow(s, "Color sensor", SensorCombo(dc.ColorSensorId, id => { dc.ColorSensorId = id; _app.MarkEdited(); }, 300, "— None —"));
            int cci = Array.IndexOf(Model.CONVERTS, dc.ColorSensorConvert); if (cci < 0) cci = 0;
            AddRow(s, "Color sensor convert", MkCombo(Model.CONVERT_LABELS, cci, i => { dc.ColorSensorConvert = Model.CONVERTS[i]; _app.MarkEdited(); }, 200));
            BuildThresholds(s, dc.Thresholds);
            FinishSection(s);
        }
    }

    private void BuildThresholds(Sec s, List<Threshold> list)
    {
        Pal p = P;
        AddPara(s, "Thresholds: when the value is greater than the limit, the color changes (highest matching limit wins).", p.Muted, 11f);
        for (int i = 0; i < list.Count; i++)
        {
            Threshold th = list[i];
            var row = new Panel { Width = s.Width, Height = 36, BackColor = p.Card, Margin = new Padding(0, 1, 0, 1) };
            var num = MkNum((decimal)Math.Clamp(th.Value, -1000000, 1000000), -1000000, 1000000, 1, v => { th.Value = (double)v; _app.MarkEdited(); }, 110);
            num.Location = new Point(0, 2);
            num.DecimalPlaces = 1;
            var col = MkColorBtn(th.Color, hx => { th.Color = hx; _app.MarkEdited(); });
            col.Location = new Point(120, 4);
            int captured = i;
            var del = MkBtn("✕", () => { list.RemoveAt(captured); _app.MarkEdited(); Rebuild(); }, "danger", 34);
            del.Location = new Point(222, 2);
            row.Controls.Add(num); row.Controls.Add(col); row.Controls.Add(del);
            s.Stack.Controls.Add(row);
        }
        AddFlow(s, MkBtn("+ Add threshold", () =>
        {
            list.Add(new Threshold { Value = 80, Color = "#f59e0b" });
            _app.MarkEdited();
            Rebuild();
        }, "tonal"));
    }

    private static ChartSpec CloneChart(ChartSpec c)
    {
        var n = (ChartSpec)MemberwiseCloneChart(c);
        return n;
    }

    private static object MemberwiseCloneChart(ChartSpec c)
    {
        return new ChartSpec
        {
            Id = c.Id, Title = c.Title, SensorId = c.SensorId, Source = c.Source, Color = c.Color, FontSize = c.FontSize,
            Decimals = c.Decimals, Convert = c.Convert, Fill = c.Fill, LineWidth = c.LineWidth, DisplayType = c.DisplayType,
            TopProcesses = c.TopProcesses, TopProcessFontSize = c.TopProcessFontSize, RangeMin = c.RangeMin, RangeMax = c.RangeMax,
            SensorId2 = c.SensorId2, Color2 = c.Color2, ZoneWarn = c.ZoneWarn, ZoneCrit = c.ZoneCrit, HistoryMinutes = c.HistoryMinutes,
            BlockX = c.BlockX, BlockY = c.BlockY, BlockW = c.BlockW, BlockH = c.BlockH,
            DynamicColor = c.DynamicColor == null ? null : new DynamicColor
            {
                Enabled = c.DynamicColor.Enabled, BaseColor = c.DynamicColor.BaseColor,
                Thresholds = c.DynamicColor.Thresholds.Select(t => new Threshold { Value = t.Value, Color = t.Color }).ToList(),
                ColorSensorId = c.DynamicColor.ColorSensorId, ColorSensorSource = c.DynamicColor.ColorSensorSource, ColorSensorConvert = c.DynamicColor.ColorSensorConvert,
            },
        };
    }

    private static SensorSpec CloneSensor(SensorSpec c)
    {
        return new SensorSpec
        {
            Id = c.Id, Label = c.Label, SensorId = c.SensorId, Source = c.Source, FontSize = c.FontSize, Decimals = c.Decimals,
            Convert = c.Convert, ChartId = c.ChartId, AlertThreshold = c.AlertThreshold, Sparkline = c.Sparkline,
            BlockX = c.BlockX, BlockY = c.BlockY, BlockW = c.BlockW, BlockH = c.BlockH,
            SensorColor = c.SensorColor == null ? null : new SensorColor
            {
                Enabled = c.SensorColor.Enabled, BaseColor = c.SensorColor.BaseColor,
                Thresholds = c.SensorColor.Thresholds.Select(t => new Threshold { Value = t.Value, Color = t.Color }).ToList(),
            },
        };
    }

    private void BuildSensorsSection(CardSpec card)
    {
        Pal p = P;
        {
            Sec s = NewSection("Sensors", "Sensor rows show a label and live value. Link a sensor to a chart to show it under that chart; unlinked sensors fill the bottom of the card.");
            for (int i = 0; i < card.Sensors.Count; i++)
            {
                SensorSpec ss = card.Sensors[i];
                int captured = i;
                bool active = i == _selSensor;
                string link = "";
                ChartSpec linked = card.Charts.FirstOrDefault(c => c.Id == ss.ChartId);
                if (linked != null) link = " → " + DashCanvas.CleanText(string.IsNullOrEmpty(linked.Title) ? Loc.T("Chart") : linked.Title);
                var row = new Panel { Width = s.Width, Height = 38, BackColor = p.Card, Margin = new Padding(0, 2, 0, 2) };
                var l = new Label
                {
                    Text = $"{i + 1}. {DashCanvas.CleanText(string.IsNullOrEmpty(ss.Label) ? Loc.T("Sensor") : ss.Label)}{link}",
                    AutoSize = false, Width = s.Width - 110, Height = 32, Location = new Point(0, 3), TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = active ? p.Accent : p.Text, BackColor = p.Card, Font = UiFonts.Get(12.5f, active), AutoEllipsis = true,
                };
                var bSel = MkBtn(active ? "Selected" : "Select", () => { _selSensor = captured; Rebuild(); }, active ? "tonal" : "secondary", 92);
                bSel.Location = new Point(s.Width - 96, 3);
                row.Controls.Add(l); row.Controls.Add(bSel);
                s.Stack.Controls.Add(row);
            }
            if (card.Sensors.Count == 0) AddPara(s, "No sensors yet. Add one below.", p.Muted, 12f);
            AddFlow(s,
                MkBtn("+ Add sensor", () =>
                {
                    card.Sensors.Add(SensorSpec.NewAdded());
                    _selSensor = card.Sensors.Count - 1;
                    _app.MarkEdited();
                    Rebuild();
                }, "primary"),
                MkBtn("Duplicate", () =>
                {
                    if (_selSensor < 0 || _selSensor >= card.Sensors.Count) return;
                    SensorSpec copy = CloneSensor(card.Sensors[_selSensor]);
                    copy.Id = Model.NewId("s_");
                    copy.Label = (string.IsNullOrEmpty(copy.Label) ? "Sensor" : copy.Label) + " copy";
                    if (copy.HasBlock)
                    {
                        copy.SetBlock(copy.BlockX + 0.03, copy.BlockY + 0.03, copy.BlockW, copy.BlockH);
                        Model.ClampBlock(copy);
                    }
                    card.Sensors.Insert(_selSensor + 1, copy);
                    _selSensor++;
                    _app.MarkEdited();
                    Rebuild();
                }, "secondary"),
                MkBtn("Remove", () =>
                {
                    if (_selSensor < 0 || _selSensor >= card.Sensors.Count) return;
                    card.Sensors.RemoveAt(_selSensor);
                    if (_selSensor >= card.Sensors.Count) _selSensor = card.Sensors.Count - 1;
                    _app.MarkEdited();
                    Rebuild();
                }, "danger"),
                MkBtn("▲ Up", () =>
                {
                    if (_selSensor <= 0) return;
                    (card.Sensors[_selSensor - 1], card.Sensors[_selSensor]) = (card.Sensors[_selSensor], card.Sensors[_selSensor - 1]);
                    _selSensor--;
                    _app.MarkEdited();
                    Rebuild();
                }, "secondary"),
                MkBtn("▼ Down", () =>
                {
                    if (_selSensor < 0 || _selSensor + 1 >= card.Sensors.Count) return;
                    (card.Sensors[_selSensor + 1], card.Sensors[_selSensor]) = (card.Sensors[_selSensor], card.Sensors[_selSensor + 1]);
                    _selSensor++;
                    _app.MarkEdited();
                    Rebuild();
                }, "secondary"));
            FinishSection(s);
        }
        if (_selSensor < 0 || _selSensor >= card.Sensors.Count) return;
        SensorSpec sensor = card.Sensors[_selSensor];
        {
            Sec s = NewSection(Loc.T("Sensor settings: ") + DashCanvas.CleanText(string.IsNullOrEmpty(sensor.Label) ? Loc.T("Sensor") : sensor.Label), null);
            var tbLabel = MkText(sensor.Label, 280, "Label");
            tbLabel.TextChanged += (_, _) => { if (_loading) return; sensor.Label = tbLabel.Text; _app.MarkEdited(); };
            AddRow(s, "Label", tbLabel);
            AddRow(s, "Sensor", SensorCombo(sensor.SensorId, id => { sensor.SensorId = id; _app.MarkEdited(); Rebuild(); }, 320));
            int fi = Array.IndexOf(Model.FONT_SIZES, sensor.FontSize); if (fi < 0) fi = 1;
            AddRow(s, "Font size", MkCombo(Model.FONT_LABELS, fi, i => { sensor.FontSize = Model.FONT_SIZES[i]; _app.MarkEdited(); }, 160));
            AddRow(s, "Decimals", MkNum(sensor.Decimals, 0, 4, 1, v => { sensor.Decimals = (int)v; _app.MarkEdited(); }));
            int ci = Array.IndexOf(Model.CONVERTS, sensor.Convert); if (ci < 0) ci = 0;
            AddRow(s, "Convert", MkCombo(Model.CONVERT_LABELS, ci, i => { sensor.Convert = Model.CONVERTS[i]; _app.MarkEdited(); Rebuild(); }, 220));
            var chartNames = new List<string> { "— Unassigned —" };
            var chartIds = new List<string> { "" };
            foreach (ChartSpec ch in card.Charts) { chartNames.Add(DashCanvas.CleanText(string.IsNullOrEmpty(ch.Title) ? "Chart" : ch.Title)); chartIds.Add(ch.Id); }
            int linkIdx = chartIds.IndexOf(sensor.ChartId ?? "");
            if (linkIdx < 0) linkIdx = 0;
            AddRow(s, "Linked chart", MkCombo(chartNames.ToArray(), linkIdx, i => { sensor.ChartId = chartIds[i]; _app.MarkEdited(); Rebuild(); }, 220));
            var tbAlert = MkText(sensor.AlertThreshold.HasValue ? sensor.AlertThreshold.Value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "", 110, "none");
            tbAlert.TextChanged += (_, _) =>
            {
                if (_loading) return;
                string t = tbAlert.Text.Trim().Replace(',', '.');
                if (t.Length == 0) { sensor.AlertThreshold = null; _app.MarkEdited(); return; }
                if (double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dv))
                {
                    sensor.AlertThreshold = dv;
                    _app.MarkEdited();
                }
            };
            AddRow(s, "Alert threshold (blank = off)", tbAlert);
            AddFlow(s, MkCheck("Sparkline", sensor.Sparkline, v => { sensor.Sparkline = v; _app.MarkEdited(); }));
            AddBlockRow(s, sensor.HasBlock, sensor.BlockX, sensor.BlockY, sensor.BlockW, sensor.BlockH,
                (bx, by, bw, bh) => sensor.SetBlock(bx, by, bw, bh), sensor.ClearBlock);
            FinishSection(s);
        }
        {
            Sec s = NewSection("Sensor color rules", "Optional: change the value color above threshold values, or use a fixed base color.");
            if (sensor.SensorColor == null) sensor.SensorColor = new SensorColor { Enabled = false, BaseColor = "#ffffff", Thresholds = new List<Threshold>() };
            SensorColor sc = sensor.SensorColor;
            AddFlow(s, MkCheck("Enable sensor color", sc.Enabled, v => { sc.Enabled = v; _app.MarkEdited(); }));
            AddRow(s, "Base color", MkColorBtn(string.IsNullOrEmpty(sc.BaseColor) ? "#ffffff" : sc.BaseColor, hx => { sc.BaseColor = hx; _app.MarkEdited(); }));
            BuildThresholds(s, sc.Thresholds);
            FinishSection(s);
        }
    }
}
