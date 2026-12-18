// Dashboard preview control: paints the live dashboard and handles card/page interactions.

using System.Drawing.Drawing2D;

namespace HardwareMonitor;

public sealed class DashboardView : Control
{
    public LayoutModel Layout = Model.Defaults();
    public DashSnapshot Sensors = new();
    public DataCache Data = new();
    public string PreviewPid = "auto";
    public string PreviewPageId = "";
    public Image Wallpaper;
    public bool MaterialDark;

    public event Action<string> CardEditRequested;
    public event Action OpenSettingsRequested;
    public event Action<string> ToggleMinMax;
    public event Action<string, int, int> ReorderCard;
    public event Action<string> RemoveCard;
    public event Action LayoutEdited;
    public event Action PreviewChanged;

    private sealed class CardHit
    {
        public string CardId = "";
        public RectangleF Rect;
        public int CardIndex;
        public List<MetricHit> Hits = new();
    }

    private readonly List<CardHit> _cards = new();
    private readonly Dictionary<string, RectangleF> _pageChips = new();
    private RectangleF _canvasRect, _emptyButton;
    private int _hover = -1;
    private bool _hoverEdit;
    private RectangleF _editChipRect;
    private string _selectedCard = "";
    private Bitmap _bgBmp;
    private string _bgKey = "";

    protected override void Dispose(bool disposing)
    {
        if (disposing) { try { _bgBmp?.Dispose(); } catch { } _bgBmp = null; }
        base.Dispose(disposing);
    }

    /// <summary>Paints the background once into a cached bitmap; gradients and the wallpaper photo
    /// are then blitted, which cuts paint time a lot on animated dashboards.</summary>
    private void PaintBgCached(Graphics g, RectangleF rect, string style, Pal pal, float fontScale)
    {
        int w = Math.Max(1, (int)MathF.Round(rect.Width)), h = Math.Max(1, (int)MathF.Round(rect.Height));
        string key = $"{w}x{h}|{style}|{pal.Bg.ToArgb()}|{pal.Accent.ToArgb()}|{pal.Light}|{(Wallpaper == null ? 0 : Wallpaper.GetHashCode())}";
        if (_bgBmp == null || _bgBmp.Width != w || _bgBmp.Height != h || _bgKey != key)
        {
            try { _bgBmp?.Dispose(); } catch { }
            _bgBmp = null;
            var bmp = new Bitmap(w, h);
            using (Graphics bg = Graphics.FromImage(bmp))
            using (var ctx = new DashCanvas(bg, new PointF(0, 0), 1f, fontScale, "sans-serif"))
                ctx.PaintBg(new RectangleF(0, 0, w, h), style, pal, Wallpaper);
            _bgBmp = bmp;
            _bgKey = key;
        }
        g.DrawImage(_bgBmp, new RectangleF(rect.X, rect.Y, w, h), new RectangleF(0, 0, w, h), GraphicsUnit.Pixel);
    }

    public DashboardView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(8, 14, 26);
    }

    public int? Pid()
    {
        if (PreviewPid == "") return null;
        if (PreviewPid == "auto")
        {
            Profile m = Layout.MatchProfile(Sensors != null ? Sensors.Game : "");
            if (m == null) return null;
            return Layout.ProfileIndex(m.Id);
        }
        return Layout.ProfileIndex(PreviewPid);
    }

    public string CurrentPageId(int? pid)
    {
        List<PageDef> pages = Layout.PagesOf(pid);
        if (pages.Count == 0) return "";
        if (!string.IsNullOrEmpty(PreviewPageId) && pages.Any(p => p.Id == PreviewPageId)) return PreviewPageId;
        string def = Layout.GetDefaultPageId(pid);
        if (!string.IsNullOrEmpty(def) && pages.Any(p => p.Id == def)) return def;
        return pages[0].Id;
    }

    public void ResetPreview()
    {
        PreviewPageId = "";
        _selectedCard = "";
    }

    private static Color Mix(Color a, Color b, float t) => Theme.Mix(a, b, t);

    private float DrawHeaderClock(DashCanvas ctx, Pal pal, float vw, bool strokeOn, string timeTxt, string dateTxt)
    {
        string style = Layout.ClockStyle ?? "classic";
        float right = vw - 24f;
        if (style == "minimal")
        {
            float w = ctx.VWidth(timeTxt, true, 28f) + 4f;
            float x = right - w;
            ctx.Text(ctx.VR(x, 8, w, 36), "right", timeTxt, 28f, true, pal.Text, strokeOn);
            return x;
        }
        if (style == "card")
        {
            float tw = ctx.VWidth(timeTxt, true, 26f);
            float dw = ctx.VWidth(dateTxt, false, 11f);
            float w = MathF.Max(tw, dw) + 32f;
            float x = right - w;
            var r = ctx.VR(x, 8, w, 54);
            ctx.FillRound(r, 12f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, 12f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            ctx.Text(ctx.VR(x + 16, 12, w - 32, 32), "right", timeTxt, 26f, true, pal.Text, strokeOn);
            if (!string.IsNullOrEmpty(dateTxt)) ctx.Text(ctx.VR(x + 16, 42, w - 32, 16), "right", dateTxt, 11f, false, pal.Muted, strokeOn);
            return x;
        }
        if (style == "bold")
        {
            float tw = ctx.VWidth(timeTxt, true, 34f);
            float dw = ctx.VWidth(dateTxt, false, 12f);
            float w = MathF.Max(tw, dw) + 4f;
            float x = right - w;
            ctx.Text(ctx.VR(x, 4, w, 42), "right", timeTxt, 34f, true, pal.Accent, strokeOn);
            if (!string.IsNullOrEmpty(dateTxt)) ctx.Text(ctx.VR(x, 44, w, 18), "right", dateTxt, 12f, false, pal.Muted, strokeOn);
            return x;
        }
        if (style == "neon")
        {
            float w = 190f;
            float x = right - w;
            ctx.Text(ctx.VR(x, 8, w, 36), "right", timeTxt, 28f, true, pal.Accent, strokeOn);
            if (!string.IsNullOrEmpty(dateTxt)) ctx.Text(ctx.VR(x, 42, w, 20), "right", dateTxt, 11.5f, false, pal.Muted, strokeOn);
            ctx.FillRound(ctx.VR(x + w - 96, 62, 96, 2), 1f * ctx.S, Theme.Alpha(pal.Accent, 0.85f));
            return x;
        }
        float cw = 190f;
        float cx = right - cw;
        ctx.Text(ctx.VR(cx, 8, cw, 36), "right", timeTxt, 28f, true, pal.Text, strokeOn);
        if (!string.IsNullOrEmpty(dateTxt)) ctx.Text(ctx.VR(cx, 42, cw, 20), "right", dateTxt, 11.5f, false, pal.Muted, strokeOn);
        return cx;
    }

    private float DrawHeaderWeather(DashCanvas ctx, Pal pal, float rightEdge, bool strokeOn)
    {
        if (!Layout.WeatherEnabled || Sensors == null || Sensors.Weather == null || !Sensors.Weather.Valid) return rightEdge;
        WeatherData w = Sensors.Weather;
        string icon = Model.WeatherIcon(w.Code, w.Day);
        string temp = Model.TempText(w.Temp) + "°C";
        string desc = Model.WeatherText(w.Code);
        string city = (w.City ?? "").Trim();
        string style = Layout.WeatherStyle ?? "inline";
        if (style == "compact")
        {
            float cwTemp = ctx.VWidth(temp, true, 17f);
            float total = 30f + 6f + cwTemp;
            float x0 = rightEdge - total;
            ctx.Text(ctx.VR(x0, 16, 30, 36), "center", icon, 24f, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + 34, 14, cwTemp + 4, 26), "left", temp, 17f, true, pal.Text, strokeOn);
            return x0;
        }
        if (style == "text")
        {
            float cwTemp = ctx.VWidth(temp, true, 17f);
            float cwDesc = ctx.VWidth(desc, false, 11f);
            float cwCity = string.IsNullOrEmpty(city) ? 0 : ctx.VWidth(city, false, 10.5f);
            float total = MathF.Max(cwTemp + 8f + cwDesc, cwCity);
            float x0 = rightEdge - total;
            ctx.Text(ctx.VR(x0, 14, cwTemp + 4, 26), "left", temp, 17f, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + cwTemp + 7, 18, cwDesc + 4, 22), "left", desc, 11f, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(city)) ctx.Text(ctx.VR(x0, 38, MathF.Max(160, cwCity + 4), 18), "left", city, 10.5f, false, pal.Muted, strokeOn);
            return x0;
        }
        if (style == "card")
        {
            float cwTemp = ctx.VWidth(temp, true, 17f);
            float cwDesc = ctx.VWidth(desc, false, 11f);
            float cwCity = string.IsNullOrEmpty(city) ? 0 : ctx.VWidth(city, false, 10.5f);
            float content = MathF.Max(30f + 6f + cwTemp + 8f + cwDesc, 34f + cwCity);
            float boxW = content + 24f;
            float x0 = rightEdge - boxW;
            var r = ctx.VR(x0, 8, boxW, 54);
            ctx.FillRound(r, 12f * ctx.S, Theme.Alpha(pal.Card, 0.78f));
            ctx.StrokeRound(r, 12f * ctx.S, Theme.Alpha(pal.Border, 0.9f), 1f);
            ctx.Text(ctx.VR(x0 + 12, 16, 30, 36), "center", icon, 24f, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + 46, 14, cwTemp + 4, 26), "left", temp, 17f, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0 + 46 + cwTemp + 7, 18, cwDesc + 4, 22), "left", desc, 11f, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(city)) ctx.Text(ctx.VR(x0 + 46, 38, MathF.Max(160, cwCity + 4), 18), "left", city, 10.5f, false, pal.Muted, strokeOn);
            return x0;
        }
        if (style == "stacked")
        {
            float cwTemp = ctx.VWidth(temp, true, 15f);
            float cwDesc = ctx.VWidth(desc, false, 9.5f);
            float cwCity = string.IsNullOrEmpty(city) ? 0 : ctx.VWidth(city, false, 9f);
            float boxW = MathF.Max(30f, MathF.Max(cwTemp, MathF.Max(cwDesc, cwCity))) + 8f;
            float x0 = rightEdge - boxW;
            ctx.Text(ctx.VR(x0, 2, boxW, 24), "center", icon, 18f, false, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0, 22, boxW, 22), "center", temp, 15f, true, pal.Text, strokeOn);
            ctx.Text(ctx.VR(x0, 40, boxW, 16), "center", desc, 9.5f, false, pal.Muted, strokeOn);
            if (!string.IsNullOrEmpty(city)) ctx.Text(ctx.VR(x0, 53, boxW, 14), "center", city, 9f, false, pal.Muted, strokeOn);
            return x0;
        }
        float cwDesc2 = ctx.VWidth(desc, false, 11f);
        float cwTemp2 = ctx.VWidth(temp, true, 17f);
        float totalV = 30f + 6f + cwTemp2 + 8f + cwDesc2;
        float ix = rightEdge - totalV;
        ctx.Text(ctx.VR(ix, 16, 30, 36), "center", icon, 24f, false, pal.Text, strokeOn);
        ctx.Text(ctx.VR(ix + 34, 14, cwTemp2 + 4, 26), "left", temp, 17f, true, pal.Text, strokeOn);
        ctx.Text(ctx.VR(ix + 34 + cwTemp2 + 7, 18, cwDesc2 + 4, 22), "left", desc, 11f, false, pal.Muted, strokeOn);
        if (!string.IsNullOrEmpty(city)) ctx.Text(ctx.VR(ix + 34, 38, 160, 18), "left", city, 10.5f, false, pal.Muted, strokeOn);
        return ix;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        _cards.Clear();
        _pageChips.Clear();
        _canvasRect = RectangleF.Empty;
        _emptyButton = RectangleF.Empty;
        if (Layout == null || Width < 50 || Height < 50)
        {
            using var b = new SolidBrush(Color.FromArgb(8, 14, 26));
            g.FillRectangle(b, ClientRectangle);
            return;
        }
        int? pid = Pid();
        Pal pal = Theme.BuildPalette(Layout, pid, MaterialDark);
        float fontScale = Math.Clamp(Layout.GetSettingsFontSize(pid) / 100f, 0.5f, 2.0f);
        string bgStyle = Layout.GetBgStyle(pid);
        var area = new RectangleF(0, 0, Width, Height);

        float vw = Math.Max(Layout.Width, 640);
        float vh = Math.Max(Layout.Height, 400);
        float s = MathF.Min(area.Width / vw, area.Height / vh);
        var origin = new PointF(area.X + (area.Width - vw * s) / 2f, area.Y + (area.Height - vh * s) / 2f);
        _canvasRect = new RectangleF(origin.X, origin.Y, vw * s, vh * s);

        using var ctx = new DashCanvas(g, origin, s, fontScale, Layout.GetFontFamily(pid));
        PaintBgCached(g, area, bgStyle, pal, fontScale);

        bool strokeOn = pal.Transparency >= 50;
        Color strokeCol = strokeOn ? (pal.Light ? Color.White : Color.Black) : Color.Empty;

        // ── Header ──────────────────────────────────────────────────────────
        float brandDp = 18.0f;
        var brand = ctx.VR(24, 14, 260, 40);
        float w1 = ctx.VWidth("Hardware ", true, brandDp);
        ctx.Text(ctx.VR(24, 14, 300, 40), "left", "Hardware ", brandDp, true, pal.Text, strokeOn);
        ctx.Text(ctx.VR(24 + w1 + 1, 14, 300, 40), "left", "Monitor", brandDp, true, pal.Accent, strokeOn);
        if (pid.HasValue)
        {
            string pname = Layout.Profiles[pid.Value].Name;
            float cw = ctx.VWidth(pname, true, 11.0f) + 26f;
            var crisp = ctx.VR(24, 46, cw, 20);
            ctx.FillRound(crisp, 10f * s, Theme.Alpha(pal.Accent, 0.18f));
            ctx.Text(crisp, "center", "Profile · " + pname, 11.0f, true, pal.Accent, strokeOn);
        }

        var (timeTxt, dateTxt) = ThemeExtra.ClockParts(Layout);
        float clockLeft = DrawHeaderClock(ctx, pal, vw, strokeOn, timeTxt, dateTxt);
        float rightEdge = clockLeft - 18f;
        float weatherLeft = DrawHeaderWeather(ctx, pal, rightEdge, strokeOn);
        if (weatherLeft < rightEdge) rightEdge = weatherLeft - 22f;
        if (Sensors != null && !string.IsNullOrEmpty(Sensors.Game))
        {
            string gm = Sensors.Game;
            float gw = ctx.VWidth(gm, true, 11f) + 30f;
            var gr = ctx.VR(rightEdge - gw, 22, gw, 26);
            ctx.FillRound(gr, 13f * s, Theme.Alpha(pal.Card, 0.55f));
            ctx.StrokeRound(gr, 13f * s, Theme.Alpha(pal.Text, 0.12f), 1f);
            ctx.FillCircle(gr.X + 13f * s, gr.Y + gr.Height / 2f, 3.5f * s, pal.Success);
            ctx.Text(new RectangleF(gr.X + 21f * s, gr.Y, gr.Width - 24f * s, gr.Height), "left", gm, 11f, true, pal.Text, strokeOn);
        }

        // ── Cards ───────────────────────────────────────────────────────────
        List<PageDef> pages = Layout.PagesOf(pid);
        string pageId = CurrentPageId(pid);
        List<int> cardIdx = Layout.CardsForPage(pid, pageId);
        float pageBarH = pages.Count > 1 ? 42f : 0f;
        var cardsArea = ctx.VR(0, 68, vw, vh - 68 - pageBarH);
        bool empty = cardIdx.Count == 0;

        if (!empty)
        {
            const int COLS = 12;
            const int PAD = 12;
            const int GAP = 10;
            // One 12-bit mask per grid row (no big bool[,] allocation on every paint).
            var occ = new int[1025];
            var slots = new List<(int r, int c, int cs, int rs)>();
            int cursorRow = 0, cursorCol = 0;
            foreach (int ci in cardIdx)
            {
                CardSpec card = Layout.CardsOf(pid)[ci];
                int cs = Math.Clamp(card.ColSpan, 1, 12);
                int rs = Math.Clamp(card.RowSpan, 1, 1024);
                int r = cursorRow, c = cursorCol;
                while (true)
                {
                    if (c + cs > COLS) { r++; c = 0; continue; }
                    if (r + rs > 1024) { r = Math.Max(0, 1024 - rs); c = 0; break; }
                    int mask = ((1 << cs) - 1) << c;
                    bool fits = true;
                    for (int rr = r; rr < r + rs && fits; rr++)
                        if ((occ[rr] & mask) != 0) fits = false;
                    if (fits) break;
                    c++;
                }
                int placed = ((1 << cs) - 1) << c;
                for (int rr = r; rr < Math.Min(r + rs, 1024); rr++) occ[rr] |= placed;
                slots.Add((r, c, cs, rs));
                cursorRow = r; cursorCol = c + cs;
                if (cursorCol >= COLS) { cursorRow++; cursorCol = 0; }
            }
            int totalRows = Math.Max(1, slots.Max(sl => sl.r + sl.rs));
            float usableW = MathF.Max(vw - PAD * 2f, 20f);
            float usableH = MathF.Max(vh - 68f - pageBarH - PAD * 2f, 20f);
            float colW = MathF.Max((usableW - GAP * (COLS - 1f)) / COLS, 1f);
            float rowH = MathF.Max((usableH - GAP * (totalRows - 1f)) / totalRows, 1f);
            for (int k = 0; k < cardIdx.Count; k++)
            {
                int ci = cardIdx[k];
                var (r, c, cs, rs) = slots[k];
                float x = PAD + c * (colW + GAP);
                float y = 68f + PAD + r * (rowH + GAP);
                float w = cs * colW + (cs - 1f) * GAP;
                float h = rs * rowH + (rs - 1f) * GAP;
                RectangleF rect = ctx.VR(x, y, w, h);
                CardSpec card = Layout.CardsOf(pid)[ci];
                var hits = new List<MetricHit>();
                using (var canvasCard = new DashCanvas(g, rect.Location, s, fontScale, Layout.GetFontFamily(pid)))
                {
                    var renderer = new CardRenderer(canvasCard, pal, Layout, Sensors ?? new DashSnapshot(), Data, false, rect);
                    renderer.DrawCard(rect, card, false, hits);
                }
                _cards.Add(new CardHit { CardId = card.Id, Rect = rect, CardIndex = ci, Hits = hits });
            }
        }

        // ── Page bar ────────────────────────────────────────────────────────
        if (pages.Count > 1)
        {
            float barH = 42f;
            RectangleF bar = ctx.VR(0, vh - barH, vw, barH);
            ctx.GradientV(bar, Theme.Alpha(pal.Bg, 0f), Theme.Alpha(pal.Bg, 0.72f), Theme.Alpha(pal.Bg, 0.90f));
            float x = 12f;
            foreach (PageDef pg in pages)
            {
                string name = DashCanvas.CleanText(pg.Name);
                float tw = ctx.VWidth(name, true, 12f) + 28f;
                RectangleF r = ctx.VR(x, vh - barH + 4f, tw, 32f);
                _pageChips[pg.Id] = r;
                bool active = pg.Id == pageId;
                Color bg = active ? pal.Accent : Mix(pal.Card, pal.Text, 0.06f);
                Color bd = active ? pal.Accent : Mix(pal.Card, pal.Text, 0.14f);
                ctx.FillRound(r, pal.ButtonRadius() * s, bg);
                ctx.StrokeRound(r, pal.ButtonRadius() * s, bd, 1f);
                ctx.Text(r, "center", name, 12f, true, active ? pal.OnAccent : pal.Text);
                x += tw + 6f;
            }
        }

        // ── Empty state ─────────────────────────────────────────────────────
        if (empty)
        {
            float cx = origin.X + vw * 0.5f * s;
            float cy = cardsArea.Y + cardsArea.Height / 2f - 14f * s;
            ctx.Text(new RectangleF(cx - 80 * s, cy - 118 * s, 160 * s, 64 * s), "center", "▦", 46f, true, pal.Accent, strokeOn);
            bool multi = pages.Count > 1;
            ctx.Text(new RectangleF(cx - 280 * s, cy - 44 * s, 560 * s, 32 * s), "center", multi ? "No cards on this page" : "No cards yet", 19f, true, pal.Text, strokeOn);
            string hint = Layout.KioskMode ? "Add a card in Settings to show your sensors here." : "Add a card in Settings to show your sensors here.";
            ctx.Text(new RectangleF(cx - 320 * s, cy + 2 * s, 640 * s, 26 * s), "center", hint, 13f, false, pal.Muted, strokeOn);
            if (!Layout.KioskMode)
            {
                var br = new RectangleF(cx - 90 * s, cy + 44 * s, 180 * s, 42 * s);
                _emptyButton = br;
                ctx.FillRound(br, 12f * s, pal.Accent);
                ctx.Text(br, "center", "Open Settings", 12.5f, true, pal.OnAccent);
            }
        }

        // ── Hover highlight + edit chip ────────────────────────────────────
        int hoverIdx = _hover;
        if (hoverIdx >= 0 && hoverIdx < _cards.Count)
        {
            CardHit ch = _cards[hoverIdx];
            Color hb = pal.Hud ? Theme.Alpha(pal.Accent, 0.70f) : pal.Accent;
            ctx.StrokeRound(ch.Rect, pal.CardRadius() * s, hb, MathF.Max(2f, 2f * s));
            _editChipRect = new RectangleF(ch.Rect.Right - 74f, ch.Rect.Top + 10f, 64f, 26f);
            Color selBg = Theme.Over(pal.Accent, pal.Card);
            Color cbg = _hoverEdit ? Mix(selBg, Color.White, 0.14f) : selBg;
            ctx.FillRound(_editChipRect, 8f, cbg);
            ctx.Text(_editChipRect, "center", "Edit", 12f, true, Color.White);
        }
        else
        {
            _editChipRect = RectangleF.Empty;
        }
    }

    private int CardAt(Point p)
    {
        for (int i = 0; i < _cards.Count; i++)
            if (_cards[i].Rect.Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = CardAt(e.Location);
        bool edit = h >= 0 && _hover == h && _editChipRect.Contains(e.Location);
        if (h != _hover || edit != _hoverEdit)
        {
            _hover = h;
            _hoverEdit = edit;
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != -1 || _hoverEdit)
        {
            _hover = -1;
            _hoverEdit = false;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left)
        {
            foreach (var kv in _pageChips)
            {
                if (kv.Value.Contains(e.Location))
                {
                    PreviewPageId = kv.Key;
                    _selectedCard = "";
                    PreviewChanged?.Invoke();
                    Invalidate();
                    return;
                }
            }
            if (!_emptyButton.IsEmpty && _emptyButton.Contains(e.Location))
            {
                OpenSettingsRequested?.Invoke();
                return;
            }
            int hi = CardAt(e.Location);
            if (hi >= 0)
            {
                CardHit ch = _cards[hi];
                if (_hoverEdit && _editChipRect.Contains(e.Location))
                {
                    CardEditRequested?.Invoke(ch.CardId);
                    return;
                }
                foreach (MetricHit mh in ch.Hits)
                {
                    if (mh.Rect.Contains(e.Location))
                    {
                        ToggleMinMax?.Invoke(mh.SensorId);
                        LayoutEdited?.Invoke();
                        return;
                    }
                }
                if (e.Clicks >= 2)
                {
                    CardEditRequested?.Invoke(ch.CardId);
                    return;
                }
                _selectedCard = ch.CardId;
                return;
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            int hi = CardAt(e.Location);
            if (hi >= 0)
            {
                CardHit ch = _cards[hi];
                int? pid = Pid();
                string pageId = CurrentPageId(pid);
                List<int> pageCards = Layout.CardsForPage(pid, pageId);
                int pos = pageCards.IndexOf(ch.CardIndex);
                var menu = new ContextMenuStrip();
                menu.Items.Add("Edit card", null, (_, _) => CardEditRequested?.Invoke(ch.CardId));
                if (pos > 0) menu.Items.Add("Move earlier", null, (_, _) => ReorderCard?.Invoke(pageId, pos, pos - 1));
                if (pos >= 0 && pos + 1 < pageCards.Count) menu.Items.Add("Move later", null, (_, _) => ReorderCard?.Invoke(pageId, pos, pos + 1));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Remove card", null, (_, _) => RemoveCard?.Invoke(ch.CardId));
                menu.Show(this, e.Location);
            }
        }
    }
}

/// Small live preview of a single card (used in the card editor).
public sealed class CardPreviewControl : Control
{
    public LayoutModel Layout = Model.Defaults();
    public DashSnapshot Sensors = new();
    public DataCache Data = new();
    public string CardId = "";
    public string ProfileId = "";
    public Image Wallpaper;

    public CardPreviewControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(8, 14, 26);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int? pid = string.IsNullOrEmpty(ProfileId) ? null : Layout.ProfileIndex(ProfileId);
        Pal pal = Theme.BuildPalette(Layout, pid, false);
        var area = new RectangleF(0, 0, Width, Height);
        using var ctx = new DashCanvas(g, new PointF(0, 0), 1f, 1f, Layout.GetFontFamily(pid));
        ctx.PaintBg(area, Layout.GetBgStyle(pid), pal, Wallpaper);
        CardSpec card = Layout.CardsOf(pid).FirstOrDefault(c => c.Id == CardId);
        if (card == null) return;
        float lw = Math.Max(Layout.Width, 640), lh = Math.Max(Layout.Height, 400);
        // Size the preview card from its grid cell: 12 columns, row height from layout width.
        float padVirtual = 16f;
        float colW = (lw - 24f - 10f * 11) / 12f;
        float rowH = (lw - 24f) / 12f * 0.5625f;
        int cs = Math.Clamp(card.ColSpan, 1, 12), rs = Math.Clamp(card.RowSpan, 1, 24);
        float w = cs * colW + (cs - 1) * 10f;
        float h = rs * rowH + (rs - 1) * 10f;
        float vw = w + padVirtual * 2f, vh = h + padVirtual * 2f;
        float s = MathF.Min(Width / vw, Height / vh) * 0.94f;
        var origin = new PointF((Width - vw * s) / 2f, (Height - vh * s) / 2f);
        using var cc = new DashCanvas(g, origin, s, Math.Clamp(Layout.GetSettingsFontSize(pid) / 100f, 0.5f, 2f), Layout.GetFontFamily(pid));
        RectangleF rect = cc.VR(padVirtual, padVirtual, w, h);
        using var cardCanvas = new DashCanvas(g, rect.Location, s, Math.Clamp(Layout.GetSettingsFontSize(pid) / 100f, 0.5f, 2f), Layout.GetFontFamily(pid));
        var renderer = new CardRenderer(cardCanvas, pal, Layout, Sensors ?? new DashSnapshot(), Data, false, rect);
        renderer.DrawCard(rect, card, true, new List<MetricHit>());
    }
}
